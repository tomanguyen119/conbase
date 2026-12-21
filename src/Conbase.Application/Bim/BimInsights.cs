using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Bim;

/// <summary>
/// 4D (schedule on the model: status by date from confirmed field progress, critical path), 5D (cost on the model: each ERP amount allocated once) and the
/// model-vs-BOQ quantity check. Everything is computed on read from the ERP – the model never writes progress, quantities or cost.
/// </summary>
public sealed class BimInsightService(IBimRepository repo, BimAccess access, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit,
    IClock clock, Scheduling.ScheduleCalendarProvider calendars)
{
    private async Task<(BimModelRow Model, VersionRow Version)> ModelForProjectAsync(long projectId, long modelId)
    {
        var m = await access.ModelAsync(modelId, Permissions.Bim.View);
        if (m.ProjectId != projectId) throw new NotFoundException("Mô hình BIM", modelId);
        return (m, await access.VersionAsync(m, null));
    }

    // ================================================================ 4D
    public async Task<FourDDto> FourDAsync(long projectId, long modelId, DateOnly? date)
    {
        var (m, v) = await ModelForProjectAsync(projectId, modelId);
        var at = date ?? clock.Today;
        var wbs = await repo.WbsAsync(projectId);
        var states = FourDEngine.States(wbs, await repo.VerifiedProgressAsync(projectId), at, wbs.ToDictionary(w => w.Id, w => w.Weight));
        var cpm = await CriticalPathOfAsync(wbs, await repo.DependenciesAsync(projectId));
        var facts = await repo.ElementFactsAsync(v.Id);
        var inVersion = facts.Select(f => f.GlobalId).ToHashSet(StringComparer.Ordinal);
        var links = (await repo.ActiveLinksAsync(m.Id)).Where(l => l.TargetType == "WBS" && inVersion.Contains(l.GlobalId) && states.ContainsKey(l.TargetId)).ToList();
        var byElement = links.GroupBy(l => l.GlobalId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => FourDEngine.ElementStatus(g.Select(l => states[l.TargetId].Status).ToList()), StringComparer.Ordinal);
        var elements = BimValues.FourDStatuses.ToDictionary(s => s, s => (IReadOnlyList<string>)byElement.Where(kv => kv.Value == s).Select(kv => kv.Key).ToList());
        var perWbs = links.GroupBy(l => l.TargetId).ToDictionary(g => g.Key, g => g.Select(l => l.GlobalId).Distinct().Count());
        var rows = wbs.OrderBy(w => w.WbsCode, StringComparer.Ordinal).Select(w =>
        {
            var s = states[w.Id];
            var t = cpm.Tasks.TryGetValue(w.Id, out var task) ? task : null;
            return new WbsProgressDto(w.Id, w.WbsCode, w.WbsName, s.PlannedStart, s.PlannedEnd, s.ActualStart, s.ActualEnd, s.PlannedPct, s.ActualPct,
                s.VerifiedEntries, s.Status, t?.Critical ?? false, t?.TotalFloat, perWbs.GetValueOrDefault(w.Id));
        }).ToList();
        var notes = new List<string>
        {
            "Trạng thái chỉ dựa trên kế hoạch WBS và khối lượng/tiến độ hiện trường ĐÃ XÁC NHẬN (VERIFIED) đến ngày xem – không suy luận từ hình dạng mô hình.",
        };
        var unmapped = facts.Count - byElement.Count;
        if (unmapped > 0) notes.Add($"{unmapped:N0} cấu kiện chưa liên kết hạng mục WBS nên không có trạng thái tiến độ.");
        if (wbs.Count == 0) notes.Add("Dự án chưa có WBS.");
        return new FourDDto(projectId, m.Id, v.Id, at, BimValues.FourDStatuses.ToDictionary(s => s, s => elements[s].Count), elements, rows, unmapped,
            cpm.CriticalPath, cpm.Message, cpm.Start, cpm.Finish, notes);
    }

    /// <summary>
    /// CPM over the leaf items and any item used in a dependency (a parent spanning its children is not a task of its own) – in working days of the
    /// company working calendar (D6-05).
    /// </summary>
    private async Task<FourDEngine.CpmResult> CriticalPathOfAsync(IReadOnlyList<WbsScheduleRow> wbs, IReadOnlyList<DependencyRow> deps)
    {
        var parents = wbs.Where(w => w.ParentId is not null).Select(w => w.ParentId!.Value).ToHashSet();
        var used = deps.SelectMany(d => new[] { d.PredecessorId, d.SuccessorId }).ToHashSet();
        var items = wbs.Where(w => !parents.Contains(w.Id) || used.Contains(w.Id)).ToList();
        var dates = items.Where(i => i.PlannedStart is not null && i.PlannedEnd is not null)
            .SelectMany(i => new[] { i.PlannedStart!.Value, i.PlannedEnd!.Value }).ToList();
        return FourDEngine.CriticalPath(items, deps, await calendars.AxisAsync(me.TenantId, me.CompanyId, dates));
    }

    internal async Task<(IReadOnlyList<ElementWbsStatus>, string)> ElementScheduleAsync(BimModelRow m, VersionRow v, string globalId)
    {
        var links = (await repo.ActiveLinksAsync(m.Id)).Where(l => l.TargetType == "WBS" && l.GlobalId == globalId).Select(l => l.TargetId).ToHashSet();
        if (links.Count == 0) return ([], BimValues.Unmapped);
        var wbs = await repo.WbsAsync(m.ProjectId);
        var states = FourDEngine.States(wbs, await repo.VerifiedProgressAsync(m.ProjectId), clock.Today, wbs.ToDictionary(w => w.Id, w => w.Weight));
        var list = wbs.Where(w => links.Contains(w.Id)).Select(w =>
        {
            var s = states[w.Id];
            return new ElementWbsStatus(w.Id, w.WbsCode, w.WbsName, s.PlannedStart, s.PlannedEnd, s.ActualPct, s.Status);
        }).ToList();
        return (list, FourDEngine.ElementStatus(list.Select(x => x.Status).ToList()));
    }

    // ---- dependencies (prj.WbsDependency) used by the critical path
    public async Task<IReadOnlyList<WbsDependencyDto>> DependenciesAsync(long projectId)
    {
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Project.View);
        return await repo.DependencyDtosAsync(projectId);
    }

    public async Task<WbsDependencyDto> AddDependencyAsync(long projectId, WbsDependencyInput input)
    {
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Construction.WbsManage);
        if (!BimValues.DependencyTypes.Contains(input.DependencyType)) throw ValidationException.For("dependencyType", "Loại quan hệ phải là FS, SS, FF hoặc SF.");
        if (input.LagDays is < -365 or > 365) throw ValidationException.For("lagDays", "Độ trễ phải trong khoảng -365..365 ngày.");
        if (input.PredecessorId == input.SuccessorId) throw ValidationException.For("successorId", "Một hạng mục không phụ thuộc vào chính nó.");
        var wbs = await repo.WbsAsync(projectId);
        if (wbs.All(w => w.Id != input.PredecessorId)) throw ValidationException.For("predecessorId", "Hạng mục đi trước không thuộc dự án.");
        if (wbs.All(w => w.Id != input.SuccessorId)) throw ValidationException.For("successorId", "Hạng mục đi sau không thuộc dự án.");
        if (await repo.DependencyExistsAsync(input.PredecessorId, input.SuccessorId)) throw new ConflictException("Quan hệ phụ thuộc này đã có.", "DUPLICATE");
        var deps = (await repo.DependenciesAsync(projectId)).Append(new DependencyRow(0, input.PredecessorId, input.SuccessorId, input.DependencyType, input.LagDays)).ToList();
        if (HasCycle(deps)) throw new BusinessRuleException("WBS_DEPENDENCY_CYCLE", "Quan hệ này tạo vòng lặp phụ thuộc giữa các hạng mục.");
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertDependencyAsync(me.TenantId, input, me.UserId);
            await audit.WriteAsync("CREATE", "prj.WbsDependency", newId, null, input);
            return newId;
        });
        return (await repo.DependencyDtosAsync(projectId)).Single(d => d.Id == id);
    }

    public async Task DeleteDependencyAsync(long id)
    {
        var d = await repo.DependencyAsync(me.TenantId, id) ?? throw new NotFoundException("Quan hệ phụ thuộc", id);
        await authz.EnsureProjectAccessAsync(d.ProjectId, Permissions.Construction.WbsManage);
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteDependencyAsync(id);
            await audit.WriteAsync("DELETE", "prj.WbsDependency", id, d, null);
        });
    }

    internal static bool HasCycle(IReadOnlyList<DependencyRow> deps)
    {
        var outs = deps.GroupBy(d => d.PredecessorId).ToDictionary(g => g.Key, g => g.Select(d => d.SuccessorId).ToList());
        var state = new Dictionary<long, int>(); // 1 visiting, 2 done
        bool Visit(long n)
        {
            if (state.TryGetValue(n, out var s)) return s == 1;
            state[n] = 1;
            if (outs.TryGetValue(n, out var next) && next.Any(Visit)) return true;
            state[n] = 2;
            return false;
        }
        return deps.Select(d => d.PredecessorId).Distinct().Any(Visit);
    }

    // ================================================================ 5D
    private sealed record Visibility(bool Boq, bool Budget, bool Ledger);

    private async Task<Visibility> VisibilityAsync() => new(await authz.HasPermissionAsync(Permissions.Estimate.BoqView),
        await authz.HasPermissionAsync(Permissions.Finance.BudgetView), await authz.HasPermissionAsync(Permissions.Finance.LedgerView));

    private async Task<(FiveDEngine.Result Result, IReadOnlyList<ElementFact> Facts, int BoqCount)> AllocateAsync(BimModelRow m, VersionRow v, Visibility vis)
    {
        var facts = await repo.ElementFactsAsync(v.Id);
        var links = await repo.ActiveLinksAsync(m.Id);
        var boq = vis.Boq ? await repo.BoqLinesAsync(me.TenantId, me.CompanyId, m.ProjectId) : [];
        var budget = vis.Budget ? await repo.BudgetLinesAsync(me.TenantId, m.ProjectId) : [];
        var ledger = vis.Ledger ? await repo.LedgerSumsAsync(me.TenantId, m.ProjectId) : [];
        long? fallback = boq.Count == 0 ? null : boq.Max(b => b.BoqId);
        var r = FiveDEngine.Allocate(new FiveDEngine.Inputs(facts, links, boq, fallback, budget, ledger));
        return (r, facts, boq.Select(b => b.BoqId).Distinct().Count());
    }

    private static CostRowDto Row(string key, string label, int count, FiveDEngine.Amounts a, Visibility vis) => new(key, label, count,
        vis.Boq ? a.Boq : null, vis.Budget ? a.Budget : null, vis.Ledger ? a.Committed : null, vis.Ledger ? a.Actual : null, vis.Ledger ? a.Forecast : null,
        vis.Budget && vis.Ledger ? Math.Round(a.Budget - a.Forecast, 2) : null);

    public async Task<FiveDDto> FiveDAsync(long projectId, long modelId, string? groupBy)
    {
        var (m, v) = await ModelForProjectAsync(projectId, modelId);
        var by = groupBy ?? "STOREY";
        if (!BimValues.GroupBy.Contains(by)) throw ValidationException.For("groupBy", "Nhóm theo phải là ELEMENT, STOREY, IFC_TYPE hoặc WBS.");
        var vis = await VisibilityAsync();
        if (!vis.Boq && !vis.Budget && !vis.Ledger) throw new ForbiddenException("Cần quyền xem BOQ, ngân sách hoặc sổ chi phí dự án để xem chi phí trên mô hình.");
        var (r, facts, boqCount) = await AllocateAsync(m, v, vis);
        var factBy = facts.ToDictionary(f => f.GlobalId, StringComparer.Ordinal);
        var allocated = r.Shares.Where(s => s.GlobalId is not null).ToList();
        IEnumerable<CostRowDto> rows;
        switch (by)
        {
            case "WBS":
            {
                var wbs = (await repo.WbsAsync(projectId)).ToDictionary(w => w.Id);
                rows = allocated.GroupBy(s => s.ViaWbs).Select(g => Row(g.Key?.ToString() ?? "DIRECT",
                    g.Key is { } w && wbs.TryGetValue(w, out var item) ? $"{item.WbsCode} – {item.WbsName}" : "Liên kết trực tiếp (dòng BOQ / mã chi phí)",
                    g.Select(s => s.GlobalId).Distinct().Count(), FiveDEngine.Sum(g), vis));
                break;
            }
            default:
            {
                Func<ElementFact, (string Key, string Label)> key = by switch
                {
                    "ELEMENT" => f => (f.GlobalId, $"{f.Name ?? f.GlobalId} ({f.IfcType})"),
                    "IFC_TYPE" => f => (f.IfcType, f.IfcType),
                    _ => f => (f.StoreyId?.ToString() ?? "NONE", f.StoreyName ?? "Không thuộc tầng"),
                };
                rows = allocated.GroupBy(s => key(factBy[s.GlobalId!])).Select(g => Row(g.Key.Key, g.Key.Label,
                    g.Select(s => s.GlobalId).Distinct().Count(), FiveDEngine.Sum(g), vis));
                break;
            }
        }
        var ordered = rows.OrderByDescending(x => x.Forecast ?? 0).ThenByDescending(x => x.BoqValue ?? 0).ThenByDescending(x => x.Budget ?? 0)
            .ThenBy(x => x.Label, StringComparer.Ordinal).ToList();
        const int max = 500;
        var allocatedRow = Row("ALLOCATED", "Đã phân bổ lên mô hình", allocated.Select(s => s.GlobalId).Distinct().Count(), FiveDEngine.Sum(allocated), vis);
        var unallocated = Row("UNALLOCATED", "Chưa phân bổ (chưa liên kết cấu kiện)", 0, FiveDEngine.Sum(r.Shares.Where(s => s.GlobalId is null)), vis);
        var total = Row("TOTAL", "Tổng theo ERP", allocatedRow.ElementCount, FiveDEngine.Sum(r.Shares), vis);
        var notes = new List<string>
        {
            "Mỗi khoản (dòng BOQ, dòng ngân sách, chi phí cam kết/phát sinh theo WBS + mã chi phí) chỉ được phân bổ MỘT lần: liên kết trực tiếp → cấu kiện của hạng mục WBS "
            + "→ chưa phân bổ. Tổng đã phân bổ + chưa phân bổ = tổng ERP.",
            $"Tỷ trọng chia cho cấu kiện: {r.Basis switch { "NONE" => "chưa có khoản nào phân bổ", _ => r.Basis.Replace("VOLUME", "thể tích").Replace("AREA", "diện tích").Replace("LENGTH", "chiều dài").Replace("EQUAL", "chia đều") }}.",
            "Dự báo (EAC) = max(cam kết, phát sinh) theo từng nhóm WBS + mã chi phí; chênh lệch = ngân sách − dự báo.",
        };
        if (boqCount > 1) notes.Add($"Dự án có {boqCount} BOQ đã duyệt: dòng BOQ không liên kết trực tiếp chỉ lấy theo BOQ mới nhất để không cộng trùng.");
        if (!vis.Boq) notes.Add("Bạn không có quyền xem BOQ – cột giá trị BOQ để trống.");
        if (!vis.Budget) notes.Add("Bạn không có quyền xem ngân sách – cột ngân sách để trống.");
        if (!vis.Ledger) notes.Add("Bạn không có quyền xem sổ chi phí – cột cam kết/thực tế/dự báo để trống.");
        return new FiveDDto(projectId, m.Id, v.Id, by, ordered.Take(max).ToList(), allocatedRow, unallocated, total, allocatedRow.ElementCount,
            ordered.Count > max, notes);
    }

    internal async Task<ElementCostDto?> ElementCostAsync(BimModelRow m, VersionRow v, string globalId)
    {
        var vis = await VisibilityAsync();
        if (!vis.Boq && !vis.Budget && !vis.Ledger) return null;
        var (r, _, _) = await AllocateAsync(m, v, vis);
        var mine = r.Shares.Where(s => s.GlobalId == globalId).ToList();
        if (mine.Count == 0) return null;
        var a = FiveDEngine.Sum(mine);
        return new ElementCostDto(vis.Boq ? a.Boq : null, vis.Budget ? a.Budget : null, vis.Ledger ? a.Committed : null, vis.Ledger ? a.Actual : null,
            vis.Ledger ? a.Forecast : null, r.Basis);
    }

    // ================================================================ quantity check
    public async Task<QuantityCheckDto> QuantityCheckAsync(long modelId)
    {
        var m = await access.ModelAsync(modelId, Permissions.Bim.View);
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqView);
        var v = await access.VersionAsync(m, null);
        var facts = (await repo.ElementFactsAsync(v.Id)).ToDictionary(f => f.GlobalId, StringComparer.Ordinal);
        var links = (await repo.ActiveLinksAsync(m.Id)).Where(l => l.TargetType == "BOQ_ITEM" && facts.ContainsKey(l.GlobalId))
            .GroupBy(l => l.TargetId).ToDictionary(g => g.Key, g => g.Select(l => facts[l.GlobalId]).DistinctBy(f => f.GlobalId).ToList());
        var lines = links.Count == 0 ? [] : await repo.BoqLinesAsync(me.TenantId, me.CompanyId, m.ProjectId, links.Keys.ToList());
        var result = lines.OrderBy(l => l.BoqNo).ThenBy(l => l.ItemNo, StringComparer.Ordinal).Select(l =>
        {
            var els = links[l.Id];
            var (qty, basis, missing) = QuantityRules.ModelQuantity(l.UomCode, els);
            var (diff, flag) = QuantityRules.Compare(l.Quantity, qty, basis, missing);
            return new QuantityCheckLineDto(l.Id, l.BoqNo, l.ItemNo, l.Description, l.UomCode, l.Quantity, qty, basis, diff, flag, els.Count);
        }).ToList();
        var notes = new List<string>
        {
            "Khối lượng mô hình là số tham khảo từ thuộc tính IFC của cấu kiện đã liên kết; chênh lệch là câu hỏi cho QS – hệ thống và AI không chứng nhận khối lượng.",
            $"Ngưỡng cảnh báo ±{QuantityRules.TolerancePct}%. Đơn vị m³ ↔ thể tích, m² ↔ diện tích, m ↔ chiều dài, kg/tấn ↔ khối lượng, cái/bộ/cấu kiện ↔ số cấu kiện.",
        };
        if (links.Count == 0) notes.Add("Chưa có cấu kiện nào liên kết với dòng BOQ.");
        return new QuantityCheckDto(m.Id, v.Id, result, notes);
    }
}
