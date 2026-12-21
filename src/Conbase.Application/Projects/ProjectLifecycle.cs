using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.BusinessConfig;
using Conbase.Application.Construction;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Projects;

/// <summary>Project of the caller's company in the caller's data scope for <c>permission</c> (404 otherwise – no existence leak).</summary>
public sealed class ProjectLifecycleAccess(IProjectLifecycleRepository repo, ICurrentUser me, IAuthorizationService authz)
{
    public async Task<LifecycleProject> ProjectAsync(long projectId, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var p = await repo.ProjectAsync(me.TenantId, projectId);
        if (p is null || p.CompanyId != me.CompanyId) throw new NotFoundException("Dự án", projectId);
        await authz.EnsureProjectAccessAsync(projectId, permission);
        return p;
    }

    /// <summary>Planning and schedule changes: only while the project is being planned or carried out.</summary>
    public static void RequireOpen(LifecycleProject p)
    {
        if (p.Status is not (ProjectStatus.Planning or ProjectStatus.Active))
            throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án không ở trạng thái lập kế hoạch / đang thực hiện.");
    }

    /// <summary>Closeout and handover also happen once the project is completed; a closed or cancelled project is read only.</summary>
    public static void RequireNotLocked(LifecycleProject p)
    {
        if (p.Status is ProjectStatus.Closed or ProjectStatus.Cancelled)
            throw new BusinessRuleException("PROJECT_LOCKED", "Dự án đã đóng/hủy, không thể chỉnh sửa.");
    }

    public static byte[] Rv(string? rowVersion)
    {
        if (string.IsNullOrWhiteSpace(rowVersion)) throw ValidationException.For("rowVersion", "Thiếu phiên bản dữ liệu.");
        try { return Convert.FromBase64String(rowVersion); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "Phiên bản dữ liệu không hợp lệ."); }
    }

    public static ConflictException Changed(string what) => new($"{what} vừa được người khác thay đổi. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
}

// ====================================================================================================================================== settings
/// <summary>Company settings of the project lifecycle (core.Setting – no new table). Reading is open to project viewers; changing needs core.config.manage.</summary>
public sealed class ProjectLifecycleSettingsService(IBusinessConfigRepository settings, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit)
{
    private static IReadOnlyList<string> Keys =>
        [ProjectLifecycleSettings.ScheduleChangeRequired, .. ProjectLifecycleSettings.ConfigurableKinds.Select(ProjectLifecycleSettings.CloseKey)];

    /// <summary>Company row over tenant row; anything but "true" is off.</summary>
    internal async Task<IReadOnlyDictionary<string, bool>> ReadAsync(long tenantId, long companyId)
    {
        var rows = await settings.SettingsAsync(tenantId, companyId, Keys);
        return Keys.ToDictionary(k => k, k =>
        {
            var row = rows.Where(r => r.SettingKey == k).OrderByDescending(r => r.CompanyId.HasValue).FirstOrDefault();
            return ModuleCatalog.ParseEnabled(row?.SettingValue) ?? false;
        });
    }

    internal async Task<bool> EnabledAsync(string key) => (await ReadAsync(me.TenantId, me.CompanyId)).GetValueOrDefault(key);

    private static ProjectLifecycleSettingsDto Dto(IReadOnlyDictionary<string, bool> v) => new(
        v.GetValueOrDefault(ProjectLifecycleSettings.ScheduleChangeRequired),
        ProjectLifecycleSettings.CloseChecks.Select(c => new CloseCheckSetting(c.Kind, c.Title,
            c.Locked || v.GetValueOrDefault(ProjectLifecycleSettings.CloseKey(c.Kind)), c.Locked)).ToList());

    public async Task<ProjectLifecycleSettingsDto> GetAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Project.View);
        return Dto(await ReadAsync(me.TenantId, me.CompanyId));
    }

    /// <summary>Saves the settings of the current company (company rows). Always-on checks cannot be switched off.</summary>
    public async Task<ProjectLifecycleSettingsDto> SaveAsync(ProjectLifecycleSettingsInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.ConfigManage);
        var wanted = new Dictionary<string, bool> { [ProjectLifecycleSettings.ScheduleChangeRequired] = input.ScheduleChangeRequired };
        foreach (var (kind, on) in input.CloseChecks ?? new Dictionary<string, bool>())
        {
            var def = ProjectLifecycleSettings.CloseChecks.FirstOrDefault(c => c.Kind == kind);
            if (def.Kind is null) throw ValidationException.For("closeChecks", $"Điều kiện đóng dự án không hợp lệ: {kind}.");
            if (def.Locked)
            {
                if (!on) throw ValidationException.For("closeChecks", $"\"{def.Title}\" luôn được kiểm tra (quy tắc lõi), không tắt được.");
                continue;
            }
            wanted[ProjectLifecycleSettings.CloseKey(kind)] = on;
        }
        var before = await ReadAsync(me.TenantId, me.CompanyId);
        await db.InTransactionAsync(async () =>
        {
            foreach (var (key, on) in wanted.Where(w => before.GetValueOrDefault(w.Key) != w.Value))
            {
                var id = await settings.UpsertSettingAsync(me.TenantId, me.CompanyId, key, on ? "true" : "false", me.UserId);
                await audit.WriteAsync("UPDATE", "core.Setting", id, new { Key = key, Value = before.GetValueOrDefault(key) }, new { Key = key, Value = on });
            }
        });
        return Dto(await ReadAsync(me.TenantId, me.CompanyId));
    }
}

// ====================================================================================================================================== close checks
/// <summary>
/// Conditions to complete / close a project (design 06 §2.3). The always-on kinds are read by <see cref="IProjectRepository.OpenItemsAsync"/> (BAD-001,
/// BAD-018); the kinds the company switched on (incidents, WBS cost settlements, closeout documents) are read here. Nothing is resolved for the user.
/// </summary>
public sealed class ProjectCloseChecks(IProjectLifecycleRepository repo, IProjectRepository projects, ProjectLifecycleSettingsService settings,
    ProjectLifecycleAccess access, ICurrentUser me)
{
    internal async Task<IReadOnlyList<string>> EnabledKindsAsync()
    {
        var v = await settings.ReadAsync(me.TenantId, me.CompanyId);
        return ProjectLifecycleSettings.ConfigurableKinds.Where(k => v.GetValueOrDefault(ProjectLifecycleSettings.CloseKey(k))).ToList();
    }

    /// <summary>Blocking documents of the switched-on kinds (empty when none is on or nothing blocks).</summary>
    internal async Task<IReadOnlyList<ProjectCloseBlocker>> ConfiguredBlockersAsync(long projectId)
    {
        var kinds = await EnabledKindsAsync();
        if (kinds.Count == 0) return [];
        var counts = await repo.ConfiguredOpenCountsAsync(projectId, kinds);
        var open = counts.Where(c => c.Count > 0).Select(c => c.Kind).ToList();
        if (open.Count == 0) return [];
        var items = await repo.ConfiguredOpenItemsAsync(projectId, open);
        return counts.Where(c => c.Count > 0).Select(c => new ProjectCloseBlocker(c.Kind, ProjectLifecycleSettings.TitleOf(c.Kind), c.Count, true,
            items.Where(i => i.Kind == c.Kind).ToList())).ToList();
    }

    public static string Describe(IReadOnlyList<ProjectCloseBlocker> blockers) =>
        string.Join(", ", blockers.Select(b => b.Kind == "closeout" && b.Items.Any(i => i.Status == "MISSING")
            ? "chưa lập checklist hồ sơ hoàn công" : $"{b.Count} {b.Title.ToLowerInvariant()}"));

    private static IReadOnlyList<ProjectCloseBlocker> Fixed(ProjectOpenItems open)
    {
        var counts = new Dictionary<string, int>
        {
            ["acceptances"] = open.Acceptances, ["paymentClaims"] = open.PaymentClaims, ["ncrs"] = open.Ncrs,
            ["finalSettlements"] = open.FinalSettlements, ["equipment"] = open.Equipment,
        };
        return counts.Where(c => c.Value > 0).Select(c => new ProjectCloseBlocker(c.Key, ProjectLifecycleSettings.TitleOf(c.Key), c.Value, false,
            open.Items.Where(i => i.Kind == c.Key).ToList())).ToList();
    }

    /// <summary>
    /// Called by <see cref="ProjectService.ChangeStatusAsync"/> inside its transaction before COMPLETED / CLOSED. A switched-on check that blocks →
    /// PROJECT_CLOSE_BLOCKED listing every blocking kind; only always-on kinds blocking → PROJECT_HAS_OPEN_ITEMS exactly as before (BAD-001).
    /// </summary>
    internal async Task EnsureCanCloseAsync(long projectId, string toStatus, ProjectOpenItems open)
    {
        var extra = await ConfiguredBlockersAsync(projectId);
        var label = toStatus == ProjectStatus.Completed ? "Hoàn thành" : "Đóng";
        if (extra.Count > 0)
        {
            var all = Fixed(open).Concat(extra).ToList();
            var parts = new List<string>();
            if (open.Any) parts.Add(open.Describe());
            parts.Add(Describe(extra));
            throw new ProjectCloseBlockedException($"Không thể chuyển dự án sang {label}: còn {string.Join(", ", parts)}.",
                all.ToDictionary(b => b.Kind, b => b.Items.Select(i => $"{i.Id}|{i.DocNo}|{i.Status}").ToArray()));
        }
        if (open.Any) throw new ProjectHasOpenItemsException($"Không thể chuyển dự án sang {label}: còn {open.Describe()}.", open.Details());
    }

    /// <summary>What blocks completion / closing now – shown before the user tries (read only).</summary>
    public async Task<ProjectCloseCheck> CheckAsync(long projectId)
    {
        var p = await access.ProjectAsync(projectId, Permissions.Project.View);
        var blockers = Fixed(await projects.OpenItemsAsync(projectId)).Concat(await ConfiguredBlockersAsync(projectId)).ToList();
        return new ProjectCloseCheck(projectId, p.Status, blockers.Count == 0, blockers);
    }
}

// ====================================================================================================================================== schedule guard
/// <summary>
/// <c>project.schedule.changeRequired</c> (default off): once the project has a current APPROVED baseline, the planned dates of the WBS items frozen in it
/// change only through an approved Change Request. Items added after the baseline and companies with the setting off are not affected.
/// </summary>
public sealed class ProjectScheduleGuard(IProjectLifecycleRepository repo, ProjectLifecycleSettingsService settings)
{
    public const string Code = "WBS_SCHEDULE_CHANGE_REQUIRES_CR";

    public async Task EnsureDatesMayChangeAsync(long projectId, IReadOnlyList<(long WbsItemId, DateOnly? NewStart, DateOnly? NewEnd)> changes)
    {
        if (changes.Count == 0) return;
        var wbs = (await repo.WbsAsync(projectId)).ToDictionary(w => w.Id);
        var moved = changes.Where(c => wbs.TryGetValue(c.WbsItemId, out var w) && (w.PlannedStart != c.NewStart || w.PlannedEnd != c.NewEnd)).ToList();
        if (moved.Count == 0) return;
        if (!await settings.EnabledAsync(ProjectLifecycleSettings.ScheduleChangeRequired)) return;
        if (await repo.CurrentBaselineAsync(projectId) is not { } current) return;
        var frozen = (await repo.VarianceRowsAsync(projectId, current.Id)).Where(r => r.InBaseline).Select(r => r.WbsItemId).ToHashSet();
        var blocked = moved.Where(m => frozen.Contains(m.WbsItemId)).Select(m => wbs[m.WbsItemId].WbsCode).ToList();
        if (blocked.Count == 0) return;
        throw new BusinessRuleException(Code,
            $"Dự án đã có baseline tiến độ được duyệt (V{current.BaselineNo}) và công ty yêu cầu đổi ngày qua Change Request: lập Change Request cho {string.Join(", ", blocked.Take(10))}" +
            (blocked.Count > 10 ? $" và {blocked.Count - 10} hạng mục khác." : "."));
    }
}

// ====================================================================================================================================== change requests
/// <summary>
/// Change Request of scope / schedule (design 06 §2.1): internal change of WBS dates and weights, with the scope quantities and estimated cost as its basis.
/// Approved through the workflow (PROJECT_CHANGE_REQUEST); the approval applies the new values to the WBS. A request with a contract impact links the
/// contract variation (ctr.Variation) – no figure is copied from it.
/// </summary>
public sealed class ChangeRequestService(IProjectLifecycleRepository repo, ProjectLifecycleAccess access, ICurrentUser me, IDbSession db,
    IAuditService audit, INumberingService numbering, WorkflowService workflow, IAuthorizationService authz)
{
    public async Task<IReadOnlyList<ChangeRequestDto>> ListAsync(long projectId)
    {
        await access.ProjectAsync(projectId, Permissions.Project.View);
        return await repo.ChangeRequestsAsync(projectId);
    }

    public async Task<ChangeRequestDto> GetAsync(long projectId, long id)
    {
        await access.ProjectAsync(projectId, Permissions.Project.View);
        return await LoadAsync(projectId, id);
    }

    private async Task<ChangeRequestDto> LoadAsync(long projectId, long id)
    {
        var cr = await repo.ChangeRequestAsync(me.TenantId, id);
        if (cr is null || cr.ProjectId != projectId) throw new NotFoundException("Change Request", id);
        return cr with { Items = await repo.ChangeRequestItemsAsync(id) };
    }

    private async Task<(string Title, string? Reason, long? VariationId, List<ChangeRequestItemRow> Items)> ValidateAsync(LifecycleProject p, ChangeRequestInput i)
    {
        var title = AdminService.Required(i.Title, "title");
        var reason = AdminService.Optional(i.Reason, "reason", 2000);
        if (i.VariationId is { } vid)
        {
            await authz.EnsurePermissionAsync(Permissions.Contract.View);
            var v = await repo.VariationAsync(me.TenantId, vid);
            if (v is null || v.Value.ProjectId != p.Id) throw ValidationException.For("variationId", "Phát sinh hợp đồng không thuộc dự án này.");
            if (v.Value.Status is "CANCELLED" or "REJECTED") throw ValidationException.For("variationId", "Phát sinh hợp đồng đã hủy / bị từ chối.");
        }
        var input = i.Items ?? [];
        if (input.Count == 0) throw ValidationException.For("items", "Change Request cần ít nhất một hạng mục WBS.");
        if (input.Count > 500) throw ValidationException.For("items", "Tối đa 500 hạng mục mỗi Change Request.");
        if (input.GroupBy(x => x.WbsItemId).Any(g => g.Count() > 1)) throw ValidationException.For("items", "Mỗi hạng mục WBS chỉ xuất hiện một lần.");
        var wbs = (await repo.WbsAsync(p.Id)).ToDictionary(w => w.Id);
        var rows = new List<ChangeRequestItemRow>();
        var n = 0;
        foreach (var x in input)
        {
            var field = $"items[{n}]";
            if (!wbs.TryGetValue(x.WbsItemId, out var w)) throw ValidationException.For(field, "Hạng mục WBS không thuộc dự án.");
            if (w.Status != "ACTIVE") throw ValidationException.For(field, $"Hạng mục {w.WbsCode} đang ngừng sử dụng.");
            var start = x.NewStart ?? w.PlannedStart;
            var end = x.NewEnd ?? w.PlannedEnd;
            if (start is { } s && end is { } e && e < s) throw ValidationException.For(field, $"{w.WbsCode}: ngày kết thúc phải sau ngày bắt đầu.");
            if (x.NewWeight is < 0 or > 100000) throw ValidationException.For(field, "Trọng số phải từ 0 đến 100.000.");
            if (x.OldQuantity is < 0 || x.NewQuantity is < 0) throw ValidationException.For(field, "Khối lượng không được âm.");
            if (x.EstimatedCost is { } c && Math.Abs(c) > 1_000_000_000_000_000m) throw ValidationException.For(field, "Chi phí ước tính không hợp lệ.");
            var unit = AdminService.Optional(x.Unit, field, 30);
            var note = AdminService.Optional(x.Note, field, 500);
            var changes = (x.NewStart is { } ns && ns != w.PlannedStart) || (x.NewEnd is { } ne && ne != w.PlannedEnd)
                || (x.NewWeight is { } nw && nw != w.Weight) || x.NewQuantity != x.OldQuantity || x.EstimatedCost is not (null or 0);
            if (!changes) throw ValidationException.For(field, $"{w.WbsCode}: không có thay đổi nào (ngày, trọng số, khối lượng hoặc chi phí).");
            rows.Add(new ChangeRequestItemRow(w.Id, n++, w.PlannedStart, w.PlannedEnd, w.Weight, x.NewStart, x.NewEnd,
                x.NewWeight is { } wt ? Math.Round(wt, 4) : null, unit, x.OldQuantity, x.NewQuantity, x.EstimatedCost, note));
        }
        return (title, reason, i.VariationId, rows);
    }

    public async Task<ChangeRequestDto> CreateAsync(long projectId, ChangeRequestInput input)
    {
        var p = await access.ProjectAsync(projectId, Permissions.Project.ChangeManage);
        ProjectLifecycleAccess.RequireOpen(p);
        var (title, reason, variationId, items) = await ValidateAsync(p, input);
        var id = await db.InTransactionAsync(async () =>
        {
            var no = await numbering.NextAsync("PROJECT_CHANGE_REQUEST", "CR");
            var newId = await repo.InsertChangeRequestAsync(me.TenantId, p.CompanyId, projectId, no, title, reason, variationId, me.UserId);
            await repo.ReplaceChangeRequestItemsAsync(newId, items);
            await audit.WriteAsync("CREATE", "prj.ChangeRequest", newId, null, new { projectId, no, title, variationId, Items = items.Count });
            return newId;
        });
        return await LoadAsync(projectId, id);
    }

    public async Task<ChangeRequestDto> UpdateAsync(long projectId, long id, ChangeRequestInput input)
    {
        var p = await access.ProjectAsync(projectId, Permissions.Project.ChangeManage);
        ProjectLifecycleAccess.RequireOpen(p);
        var before = await LoadAsync(projectId, id);
        if (before.Status != LifecycleStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa Change Request ở trạng thái Nháp.");
        var rv = ProjectLifecycleAccess.Rv(input.RowVersion);
        var (title, reason, variationId, items) = await ValidateAsync(p, input);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateChangeRequestAsync(id, title, reason, variationId, rv, me.UserId)) throw ProjectLifecycleAccess.Changed("Change Request");
            await repo.ReplaceChangeRequestItemsAsync(id, items);
            await audit.WriteAsync("UPDATE", "prj.ChangeRequest", id, new { before.Title, before.VariationId, Items = before.Items.Count },
                new { title, variationId, Items = items.Count });
        });
        return await LoadAsync(projectId, id);
    }

    /// <summary>Re-reads the current WBS values as the "old" ones and sends the request for approval (one pending request per WBS item at a time).</summary>
    public async Task<ChangeRequestDto> SubmitAsync(long projectId, long id, RowVersionInput input)
    {
        var p = await access.ProjectAsync(projectId, Permissions.Project.ChangeManage);
        ProjectLifecycleAccess.RequireOpen(p);
        var cr = await LoadAsync(projectId, id);
        if (cr.Status != LifecycleStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ trình Change Request ở trạng thái Nháp.");
        var rv = ProjectLifecycleAccess.Rv(input.RowVersion);
        var refreshed = (await ValidateAsync(p, new ChangeRequestInput(cr.Title, cr.Reason, cr.VariationId, cr.Items.Select(x => new ChangeRequestItemInput(
            x.WbsItemId, x.NewStart, x.NewEnd, x.NewWeight, x.Unit, x.OldQuantity, x.NewQuantity, x.EstimatedCost, x.Note)).ToList()))).Items;
        await db.InTransactionAsync(async () =>
        {
            var busy = await repo.PendingWbsItemsAsync(projectId, id);
            var clash = busy.Where(b => refreshed.Any(r => r.WbsItemId == b.WbsItemId)).ToList();
            if (clash.Count > 0)
            {
                var wbs = (await repo.WbsAsync(projectId)).ToDictionary(w => w.Id, w => w.WbsCode);
                throw new BusinessRuleException("CHANGE_REQUEST_OVERLAP", "Hạng mục đang nằm trong Change Request khác chờ duyệt: " +
                    string.Join(", ", clash.Select(c => $"{wbs.GetValueOrDefault(c.WbsItemId)} ({c.RequestNo})")) + ".");
            }
            await repo.ReplaceChangeRequestItemsAsync(id, refreshed);
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.ProjectChangeRequest, id, cr.RequestNo,
                $"Thay đổi phạm vi / tiến độ {p.ProjectCode}: {cr.Title}", refreshed.Sum(r => r.EstimatedCost ?? 0), projectId, p.BranchId));
            if (!await repo.SubmitChangeRequestAsync(id, rv, instanceId, me.UserId)) throw ProjectLifecycleAccess.Changed("Change Request");
            await audit.WriteAsync("SUBMIT", "prj.ChangeRequest", id, new { cr.Status }, new { Status = LifecycleStatus.Pending, instanceId });
        });
        return await LoadAsync(projectId, id);
    }

    public async Task<ChangeRequestDto> CancelAsync(long projectId, long id, RowVersionInput input)
    {
        await access.ProjectAsync(projectId, Permissions.Project.ChangeManage);
        var cr = await LoadAsync(projectId, id);
        if (cr.Status != LifecycleStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ hủy Change Request ở trạng thái Nháp (rút yêu cầu đang chờ trong Phê duyệt).");
        var rv = ProjectLifecycleAccess.Rv(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.CancelChangeRequestAsync(id, rv, me.UserId)) throw ProjectLifecycleAccess.Changed("Change Request");
            await audit.WriteAsync("CANCEL", "prj.ChangeRequest", id, new { cr.Status }, new { Status = LifecycleStatus.Cancelled });
        });
        return await LoadAsync(projectId, id);
    }
}

/// <summary>
/// PROJECT_CHANGE_REQUEST approved: the new dates / weights are written to the WBS (under the WBS lock, progress recomputed) – refused when the WBS moved
/// since the request was submitted (CHANGE_REQUEST_STALE: withdraw and submit again). Refused / returned / withdrawn: back to draft.
/// </summary>
public sealed class ChangeRequestHandler(IProjectLifecycleRepository repo, ConstructionService construction, IConstructionRepository constructionRepo,
    IAuditService audit, ICurrentUser me, IAuthorizationService authz) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.ProjectChangeRequest;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var cr = await repo.ChangeRequestAsync(me.TenantId, documentId);
        if (cr is null) return false;
        try { await authz.EnsureProjectAccessAsync(cr.ProjectId, Permissions.Project.View); return true; }
        catch (AppException) { return false; }
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var cr = await repo.ChangeRequestAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Change Request", instance.DocumentId);
        if (cr.Status != LifecycleStatus.Pending) throw new BusinessRuleException("INVALID_STATUS", "Change Request không ở trạng thái chờ duyệt.");
        var p = await repo.ProjectAsync(me.TenantId, cr.ProjectId) ?? throw new NotFoundException("Dự án", cr.ProjectId);
        ProjectLifecycleAccess.RequireOpen(p);
        await constructionRepo.WbsRowsAsync(cr.ProjectId, forUpdate: true); // same lock as every WBS change
        var wbs = (await repo.WbsAsync(cr.ProjectId)).ToDictionary(w => w.Id);
        var items = await repo.ChangeRequestItemsAsync(cr.Id);
        var stale = items.Where(i => !wbs.TryGetValue(i.WbsItemId, out var w) || w.PlannedStart != i.OldStart || w.PlannedEnd != i.OldEnd || w.Weight != i.OldWeight)
            .Select(i => i.WbsCode).ToList();
        if (stale.Count > 0)
            throw new BusinessRuleException("CHANGE_REQUEST_STALE",
                $"WBS đã thay đổi sau khi trình Change Request {cr.RequestNo} ({string.Join(", ", stale)}) – người lập cần rút yêu cầu và trình lại với số liệu hiện hành.");
        var weightChanged = false;
        foreach (var i in items)
        {
            var w = wbs[i.WbsItemId];
            var start = i.NewStart ?? w.PlannedStart;
            var end = i.NewEnd ?? w.PlannedEnd;
            if (start is { } s && end is { } e && e < s)
                throw new BusinessRuleException("CHANGE_REQUEST_STALE", $"{w.WbsCode}: ngày kết thúc mới trước ngày bắt đầu.");
            var weight = i.NewWeight ?? w.Weight;
            weightChanged |= weight != w.Weight;
            if (start != w.PlannedStart || end != w.PlannedEnd || weight != w.Weight)
                await repo.ApplyToWbsAsync(w.Id, start, end, weight, me.UserId);
        }
        if (weightChanged) await construction.RecomputeAsync(cr.ProjectId);
        if (!await repo.SetChangeRequestStatusAsync(cr.Id, LifecycleStatus.Pending, LifecycleStatus.Approved, me.UserId))
            throw new BusinessRuleException("INVALID_STATUS", "Change Request không ở trạng thái chờ duyệt.");
        await audit.WriteAsync("WORKFLOW_APPROVE", "prj.ChangeRequest", cr.Id, new { cr.Status },
            new { Status = LifecycleStatus.Approved, WorkflowInstanceId = instance.Id, Applied = items.Select(i => new { i.WbsItemId, i.NewStart, i.NewEnd, i.NewWeight }) });
    }

    private async Task BackAsync(InstanceRow instance, string action)
    {
        if (await repo.SetChangeRequestStatusAsync(instance.DocumentId, LifecycleStatus.Pending, LifecycleStatus.Draft, me.UserId))
            await audit.WriteAsync("WORKFLOW_" + action, "prj.ChangeRequest", instance.DocumentId, new { Status = LifecycleStatus.Pending },
                new { Status = LifecycleStatus.Draft, WorkflowInstanceId = instance.Id });
    }

    public Task OnRejectedAsync(InstanceRow instance) => BackAsync(instance, "REJECT");
    public Task OnReturnedAsync(InstanceRow instance) => BackAsync(instance, "RETURN");
    public Task OnCancelledAsync(InstanceRow instance) => BackAsync(instance, "WITHDRAW");
}

// ====================================================================================================================================== baselines
/// <summary>
/// Baseline approval (design 06 §2.2): a frozen WBS version (prj.WbsBaseline, created as DRAFT by the WBS Builder) is submitted through the workflow
/// (WBS_BASELINE); approved, it becomes the project's current baseline (one per project) used by the schedule variance and by the schedule guard.
/// Baselines created before V123 are APPROVED (history unchanged).
/// </summary>
public sealed class BaselineApprovalService(IProjectLifecycleRepository repo, IWbsBuilderRepository wbs, ProjectLifecycleAccess access, ICurrentUser me,
    IDbSession db, IAuditService audit, WorkflowService workflow, IClock clock)
{
    public async Task<WbsBaselineDto> SubmitAsync(long projectId, long baselineId)
    {
        var p = await access.ProjectAsync(projectId, Permissions.Construction.WbsManage);
        ProjectLifecycleAccess.RequireOpen(p);
        var b = await repo.BaselineAsync(me.TenantId, baselineId);
        if (b is null || b.ProjectId != projectId) throw new NotFoundException("Baseline", baselineId);
        if (b.Status != LifecycleStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ trình duyệt baseline ở trạng thái Nháp.");
        await db.InTransactionAsync(async () =>
        {
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.WbsBaseline, b.Id, $"{p.ProjectCode}-V{b.BaselineNo}",
                $"Baseline tiến độ V{b.BaselineNo} – {b.BaselineName} ({p.ProjectCode})", null, projectId, p.BranchId));
            if (!await repo.SubmitBaselineAsync(b.Id, instanceId, me.UserId)) throw ProjectLifecycleAccess.Changed("Baseline");
            await audit.WriteAsync("SUBMIT", "prj.WbsBaseline", b.Id, new { b.Status }, new { Status = LifecycleStatus.Pending, instanceId });
        });
        return (await wbs.BaselineAsync(projectId, baselineId))!;
    }

    public async Task<WbsBaselineDto?> CurrentAsync(long projectId)
    {
        await access.ProjectAsync(projectId, Permissions.Project.View);
        return await repo.CurrentBaselineAsync(projectId);
    }

    /// <summary>Planned / actual dates of every WBS item against the current approved baseline (empty lines when the project has none).</summary>
    public async Task<ScheduleVariance> VarianceAsync(long projectId)
    {
        await access.ProjectAsync(projectId, Permissions.Project.View);
        var today = clock.Today;
        var current = await repo.CurrentBaselineAsync(projectId);
        if (current is null) return new ScheduleVariance(projectId, null, today, 0, []);
        var lines = (await repo.VarianceRowsAsync(projectId, current.Id)).Select(r => Line(r, today)).ToList();
        return new ScheduleVariance(projectId, current, today, lines.Count(l => l.Late), lines);
    }

    /// <summary>Slip = days after the baseline date (negative = earlier); finish uses the actual end when done, else the planned end. Late: a leaf
    /// of the baseline not finished after its baseline end.</summary>
    public static ScheduleVarianceLine Line(VarianceRow r, DateOnly today)
    {
        int? Slip(DateOnly? baseline, DateOnly? now) => baseline is { } b && now is { } n ? n.DayNumber - b.DayNumber : null;
        var finish = r.ActualEnd ?? r.PlannedEnd;
        var late = r.InBaseline && r.IsLeaf && r.BaselineEnd is { } be && r.ActualEnd is null && r.ProgressPercent < 100 && today > be;
        return new ScheduleVarianceLine(r.WbsItemId, r.WbsCode, r.WbsName, r.BaselineStart, r.BaselineEnd, r.PlannedStart, r.PlannedEnd, r.ActualStart, r.ActualEnd,
            r.ProgressPercent, Slip(r.BaselineStart, r.ActualStart ?? r.PlannedStart), Slip(r.BaselineEnd, finish), late);
    }
}

/// <summary>WBS_BASELINE approved → APPROVED and current (the previous current one stops being current); refused / returned / withdrawn → DRAFT.</summary>
public sealed class WbsBaselineHandler(IProjectLifecycleRepository repo, IAuditService audit, ICurrentUser me, IAuthorizationService authz) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.WbsBaseline;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var b = await repo.BaselineAsync(me.TenantId, documentId);
        if (b is null) return false;
        try { await authz.EnsureProjectAccessAsync(b.ProjectId, Permissions.Project.View); return true; }
        catch (AppException) { return false; }
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var b = await repo.BaselineAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Baseline", instance.DocumentId);
        var before = await repo.CurrentBaselineAsync(b.ProjectId);
        if (!await repo.ApproveBaselineAsync(b.ProjectId, b.Id, me.UserId))
            throw new BusinessRuleException("INVALID_STATUS", "Baseline không ở trạng thái chờ duyệt.");
        await audit.WriteAsync("WORKFLOW_APPROVE", "prj.WbsBaseline", b.Id, new { b.Status, PreviousCurrentId = before?.Id },
            new { Status = LifecycleStatus.Approved, IsCurrent = true, WorkflowInstanceId = instance.Id });
    }

    private async Task BackAsync(InstanceRow instance, string action)
    {
        if (await repo.SetBaselineStatusAsync(instance.DocumentId, LifecycleStatus.Pending, LifecycleStatus.Draft, me.UserId))
            await audit.WriteAsync("WORKFLOW_" + action, "prj.WbsBaseline", instance.DocumentId, new { Status = LifecycleStatus.Pending },
                new { Status = LifecycleStatus.Draft, WorkflowInstanceId = instance.Id });
    }

    public Task OnRejectedAsync(InstanceRow instance) => BackAsync(instance, "REJECT");
    public Task OnReturnedAsync(InstanceRow instance) => BackAsync(instance, "RETURN");
    public Task OnCancelledAsync(InstanceRow instance) => BackAsync(instance, "WITHDRAW");
}

// ====================================================================================================================================== weekly plan
/// <summary>Weekly plan (design 06 §2.2): a report of the project's tasks (prj.ProjectTask) whose dates fall in the week – no table of its own.</summary>
public sealed class WeeklyPlanService(IProjectLifecycleRepository repo, ProjectLifecycleAccess access, ICurrentUser me, IClock clock)
{
    /// <summary>Monday of the week of <paramref name="d"/>.</summary>
    public static DateOnly WeekStartOf(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    public async Task<WeeklyPlan> GetAsync(long projectId, DateOnly? weekOf)
    {
        await access.ProjectAsync(projectId, Permissions.WorkTask.View);
        var start = WeekStartOf(weekOf ?? clock.Today);
        var end = start.AddDays(6);
        var tasks = await repo.WeeklyTasksAsync(me.TenantId, projectId, start, end, clock.Today);
        return new WeeklyPlan(projectId, start, end, tasks.Count, tasks.Count(t => t.Status == "DONE"), tasks.Count(t => t.Overdue), tasks);
    }
}
