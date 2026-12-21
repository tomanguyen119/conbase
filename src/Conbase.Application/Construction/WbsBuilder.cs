using System.Globalization;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Documents;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Construction;

// ---- WBS Builder (V062) ---------------------------------------------------------------------------------------------------------
// The project WBS stays prj.WbsItem (no parallel structure). This service adds what building a WBS needs: moving branches, stopping items, copying a
// tree from another project or a company template, creating one from a BOQ, Excel import / export and frozen versions (baselines) to compare with.

/// <summary>A WBS item with every attribute that can be copied, exported or frozen.</summary>
public sealed record WbsNode(long Id, long? ParentId, string WbsCode, string WbsName, string? NodeType, string? Description, int Level, int SortOrder,
    DateOnly? PlannedStart, DateOnly? PlannedEnd, decimal Weight, decimal ProgressPercent, string Status, bool IsMilestone);

public sealed record WbsMoveItem(long Id, long? ParentId, int SortOrder);
public sealed record WbsMoveInput(IReadOnlyList<WbsMoveItem> Items);
public sealed record WbsStatusInput(string Status);
public sealed record WbsNextCode(string Code);
/// <summary>V069: company WBS settings – <c>CodePattern</c> null = suggestion "parent code + .NN".</summary>
public sealed record WbsSettingDto(string? CodePattern, DateTime? UpdatedAt, string? UpdatedByName, string? RowVersion);
public sealed record WbsSettingInput(string? CodePattern, string? RowVersion);
public sealed record WbsCostBearingInput(bool IsCostBearing);

/// <summary>Copy a tree into the project: from another project (SourceProjectId) or from a company template (TemplateId); CodePrefix is put in front of every
/// copied code; TargetParentId = the item the tree goes under (null = top level).</summary>
public sealed record WbsCopyInput(long? SourceProjectId, long? TemplateId, string? CodePrefix, long? TargetParentId);
public sealed record WbsFromBoqInput(long BoqId, string? CodePrefix, long? TargetParentId);
public sealed record WbsBuildResult(int Created, ProjectProgress Progress);

public sealed record WbsImportError(int Row, string Message);
public sealed record WbsImportResult(bool Applied, int Created, int Updated, int Unchanged, IReadOnlyList<WbsImportError> Errors, ProjectProgress? Progress);

public sealed record WbsTemplateDto(long Id, string TemplateCode, string TemplateName, string? Description, int ItemCount, DateTime CreatedAt, string? CreatedByName);
public sealed record WbsTemplateItemDto(long Id, long? ParentItemId, string WbsCode, string WbsName, string? NodeType, string? Description, int Level, int SortOrder,
    decimal Weight, bool IsMilestone);
public sealed record WbsTemplateDetail(WbsTemplateDto Template, IReadOnlyList<WbsTemplateItemDto> Items);
public sealed record WbsTemplateInput(string TemplateCode, string TemplateName, string? Description);

/// <summary>D6-03 (V123): <c>Status</c> DRAFT / PENDING / APPROVED (approval through wf WBS_BASELINE); <c>IsCurrent</c> = the project's current approved
/// baseline (one per project). Baselines saved before V123 are APPROVED.</summary>
public sealed record WbsBaselineDto(long Id, int BaselineNo, string BaselineName, string? Note, int ItemCount, decimal ProgressPercent, DateTime CreatedAt,
    string? CreatedByName, string Status, bool IsCurrent, long? WorkflowInstanceId, DateTime? SubmittedAt, DateTime? ApprovedAt);
public sealed record WbsBaselineInput(string BaselineName, string? Note);
/// <summary>One line of a baseline ↔ current comparison: ADDED (only now), REMOVED (only in the baseline), CHANGED (fields listed) or SAME.</summary>
public sealed record WbsCompareLine(long WbsItemId, string WbsCode, string WbsName, string Change, IReadOnlyList<string> Fields, WbsNode? Baseline, WbsNode? Current);
public sealed record WbsCompareResult(WbsBaselineDto Baseline, int Added, int Removed, int Changed, IReadOnlyList<WbsCompareLine> Lines);

/// <summary>A BOQ line usable to create WBS items.</summary>
public sealed record BoqLineForWbs(long Id, long? ParentItemId, string ItemNo, string ItemType, string Description, int SortOrder);

public interface IWbsBuilderRepository
{
    Task<IReadOnlyList<WbsNode>> NodesAsync(long projectId);
    Task SetStatusAsync(long projectId, IReadOnlyCollection<long> ids, string status, long userId);
    Task MoveAsync(long id, long? parentId, int sortOrder, long userId);
    Task UpdateAttributesAsync(long id, WbsNode n, long userId);
    Task SetCostBearingAsync(long projectId, long id, bool isCostBearing, long userId);
    Task<bool?> CostBearingAsync(long projectId, long id);
    /// <summary>Code of the project and the WBS code pattern of the company that owns it (null when none is set).</summary>
    Task<(string ProjectCode, string? CodePattern)> ProjectPatternAsync(long projectId);
    Task<WbsSettingDto> SettingAsync(long tenantId, long companyId);
    Task<bool> SaveSettingAsync(long tenantId, long companyId, string? pattern, byte[]? rowVersion, long userId);

    Task<(long ProjectId, long CompanyId, string Status)?> BoqAsync(long tenantId, long boqId);
    Task<IReadOnlyList<BoqLineForWbs>> BoqLinesAsync(long boqId);

    Task<IReadOnlyList<WbsTemplateDto>> TemplatesAsync(long tenantId, long companyId);
    Task<WbsTemplateDto?> TemplateAsync(long tenantId, long companyId, long id);
    Task<IReadOnlyList<WbsTemplateItemDto>> TemplateItemsAsync(long templateId);
    Task<bool> TemplateCodeTakenAsync(long companyId, string code);
    Task<long> InsertTemplateAsync(long tenantId, long companyId, WbsTemplateInput i, int itemCount, long userId);
    Task<long> InsertTemplateItemAsync(long templateId, long? parentItemId, WbsNode n);
    Task DeleteTemplateAsync(long id, long userId);

    Task<IReadOnlyList<WbsBaselineDto>> BaselinesAsync(long projectId);
    Task<WbsBaselineDto?> BaselineAsync(long projectId, long id);
    Task<IReadOnlyList<WbsNode>> BaselineNodesAsync(long baselineId);
    /// <summary>Freezes the current tree (locks the project's baselines so two users cannot take the same number).</summary>
    Task<long> InsertBaselineAsync(long tenantId, long projectId, WbsBaselineInput i, decimal progress, long userId);
}

public sealed class WbsBuilderService(ConstructionService construction, IConstructionRepository repo, IWbsBuilderRepository wbs, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit, ISpreadsheetReader sheets, Projects.ProjectScheduleGuard scheduleGuard)
{
    public const int MaxLevels = 10;
    public const int MaxImportRows = 3000;
    private static readonly string[] Statuses = ["ACTIVE", "INACTIVE"];

    /// <summary>How many levels lie below <paramref name="id"/> (0 for a leaf).</summary>
    public static int SubtreeDepth(IReadOnlyList<WbsRow> rows, long id)
    {
        var kids = rows.ToLookup(r => r.ParentId);
        int Depth(long x, int guard) => guard > 50 ? 0 : kids[x].Select(k => 1 + Depth(k.Id, guard + 1)).DefaultIfEmpty(0).Max();
        return Depth(id, 0);
    }

    private Task OpenAsync(long projectId) => construction.ProjectAccessAsync(projectId, Permissions.Construction.WbsManage, requireOpen: true);

    // ------------------------------------------------------------------ next code
    /// <summary>Suggests the next free code: parent code + "." + next number among the siblings (two digits), or the next top-level number.</summary>
    public async Task<WbsNextCode> NextCodeAsync(long projectId, long? parentId)
    {
        await construction.ProjectAccessAsync(projectId, Permissions.Project.View);
        var nodes = await wbs.NodesAsync(projectId);
        // the pattern of the company that owns the project (not of the company the user is working in)
        var (projectCode, pattern) = await wbs.ProjectPatternAsync(projectId);
        if (pattern is not null && WbsCodePattern.Suggest(pattern, projectCode ?? "", nodes, parentId) is { } byPattern)
            return new WbsNextCode(byPattern);
        return new WbsNextCode(SuggestCode(nodes, parentId));
    }

    // ------------------------------------------------------------------ V069 settings and "receives cost"
    public async Task<WbsSettingDto> SettingAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Construction.WbsManage);
        return await wbs.SettingAsync(me.TenantId, me.CompanyId);
    }

    /// <summary>Saves the company's WBS code pattern (null / empty = back to "parent code + .NN"). Existing codes are never renamed.</summary>
    public async Task<WbsSettingDto> SaveSettingAsync(WbsSettingInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Construction.WbsManage);
        var pattern = string.IsNullOrWhiteSpace(input.CodePattern) ? null : input.CodePattern.Trim();
        if (pattern is not null && WbsCodePattern.Validate(pattern) is { } err) throw ValidationException.For("codePattern", err);
        byte[]? rv = null;
        if (!string.IsNullOrEmpty(input.RowVersion))
        {
            try { rv = Convert.FromBase64String(input.RowVersion); }
            catch (FormatException) { throw ValidationException.For("rowVersion", "Phiên bản dữ liệu không hợp lệ."); }
        }
        var before = await wbs.SettingAsync(me.TenantId, me.CompanyId);
        await db.InTransactionAsync(async () =>
        {
            if (!await wbs.SaveSettingAsync(me.TenantId, me.CompanyId, pattern, rv, me.UserId))
                throw new ConflictException("Thiết lập WBS vừa được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "prj.WbsSetting", me.CompanyId, new { before.CodePattern }, new { CodePattern = pattern });
        });
        return await wbs.SettingAsync(me.TenantId, me.CompanyId);
    }

    /// <summary>
    /// Sets whether an item receives cost. Off = a summary / heading item: cost allocations and documents may no longer put cost on it (cost already
    /// recorded on it stays and still shows; move it with a new allocation if needed).
    /// </summary>
    public async Task<ProjectProgress> SetCostBearingAsync(long projectId, long id, WbsCostBearingInput input)
    {
        await OpenAsync(projectId);
        var current = await wbs.CostBearingAsync(projectId, id) ?? throw new NotFoundException("Hạng mục WBS", id);
        if (current != input.IsCostBearing)
            await db.InTransactionAsync(async () =>
            {
                await wbs.SetCostBearingAsync(projectId, id, input.IsCostBearing, me.UserId);
                await audit.WriteAsync("UPDATE", "prj.WbsItem", id, new { IsCostBearing = current }, new { input.IsCostBearing });
            });
        return await construction.BuildProgressAsync(projectId);
    }

    internal static string SuggestCode(IReadOnlyList<WbsNode> nodes, long? parentId)
    {
        var taken = nodes.Select(n => n.WbsCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var parent = parentId is { } p ? nodes.FirstOrDefault(n => n.Id == p) : null;
        var prefix = parent is null ? "" : parent.WbsCode + ".";
        var siblings = nodes.Where(n => n.ParentId == parentId).Select(n => n.WbsCode).ToList();
        var max = 0;
        foreach (var c in siblings)
        {
            var tail = c.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? c[prefix.Length..] : c;
            var digits = new string(tail.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
            if (digits.Length > 0 && digits.Length <= 6 && int.TryParse(digits, out var v)) max = Math.Max(max, v);
        }
        for (var n = max + 1; ; n++)
        {
            var code = prefix + n.ToString("00", CultureInfo.InvariantCulture);
            if (!taken.Contains(code)) return code;
        }
    }

    // ------------------------------------------------------------------ move (drag and drop / up-down, as one batch)
    /// <summary>
    /// Moves and reorders items in one transaction (the screen sends the new parent and order of every item it changed). Checks: items and parents of the
    /// project, no cycle, at most 10 levels, a parent that has progress reports cannot receive children, an inactive parent cannot receive new children.
    /// Levels and progress are recomputed.
    /// </summary>
    public async Task<ProjectProgress> MoveAsync(long projectId, WbsMoveInput input)
    {
        await OpenAsync(projectId);
        if (input.Items is not { Count: > 0 }) throw ValidationException.For("items", "Chưa có hạng mục nào được di chuyển.");
        if (input.Items.Count > 2000) throw ValidationException.For("items", "Tối đa 2.000 hạng mục mỗi lần.");
        if (input.Items.Select(i => i.Id).Distinct().Count() != input.Items.Count) throw ValidationException.For("items", "Một hạng mục xuất hiện hai lần.");
        await db.InTransactionAsync(async () =>
        {
            await repo.WbsRowsAsync(projectId, forUpdate: true);
            var nodes = (await wbs.NodesAsync(projectId)).ToDictionary(n => n.Id);
            var parentOf = nodes.Values.ToDictionary(n => n.Id, n => n.ParentId);
            foreach (var m in input.Items)
            {
                if (!nodes.ContainsKey(m.Id)) throw ValidationException.For("items", $"Hạng mục {m.Id} không thuộc dự án.");
                if (m.ParentId is { } p && !nodes.ContainsKey(p)) throw ValidationException.For("items", $"Hạng mục cha {p} không thuộc dự án.");
                if (m.SortOrder is < 0 or > 1_000_000) throw ValidationException.For("items", "Thứ tự không hợp lệ.");
                parentOf[m.Id] = m.ParentId;
            }
            // the resulting tree: no cycle, depth ≤ 10
            int LevelOf(long id)
            {
                var lvl = 1;
                var seen = new HashSet<long> { id };
                for (var x = parentOf[id]; x is { } xv; x = parentOf[xv])
                {
                    if (!seen.Add(xv)) throw ValidationException.For("items", $"Không chọn chính hạng mục {nodes[id].WbsCode} hoặc hạng mục con của nó làm cha.");
                    lvl++;
                }
                return lvl;
            }
            foreach (var id in nodes.Keys)
                if (LevelOf(id) > MaxLevels) throw ValidationException.For("items", $"WBS tối đa {MaxLevels} cấp ({nodes[id].WbsCode}).");
            var moved = input.Items.Where(m => m.ParentId != nodes[m.Id].ParentId).ToList();
            foreach (var m in moved)
            {
                if (m.ParentId is not { } p) continue;
                if (nodes[p].Status != "ACTIVE") throw ValidationException.For("items", $"{nodes[p].WbsCode} đang ngừng sử dụng – không thêm hạng mục con.");
                if (await repo.WbsLiveEntryCountAsync(p) > 0)
                    throw ValidationException.For("items", $"{nodes[p].WbsCode} đã có báo cáo tiến độ – chỉ hạng mục lá được báo cáo, không thêm hạng mục con.");
            }
            foreach (var m in input.Items)
                if (m.ParentId != nodes[m.Id].ParentId || m.SortOrder != nodes[m.Id].SortOrder) await wbs.MoveAsync(m.Id, m.ParentId, m.SortOrder, me.UserId);
            await repo.RelevelWbsAsync(projectId);
            await construction.RecomputeAsync(projectId);
            await audit.WriteAsync("MOVE", "prj.WbsItem", projectId, null,
                new { items = input.Items.Select(m => new { m.Id, from = nodes[m.Id].ParentId, to = m.ParentId, m.SortOrder }) });
        });
        return await construction.BuildProgressAsync(projectId);
    }

    // ------------------------------------------------------------------ stop / resume
    /// <summary>Stopping an item stops its whole branch (old documents and reported progress stay; no new progress report or new child). Resuming needs an
    /// active parent and resumes only that item.</summary>
    public async Task<ProjectProgress> SetStatusAsync(long projectId, long id, string status)
    {
        await OpenAsync(projectId);
        if (!Statuses.Contains(status)) throw ValidationException.For("status", "Trạng thái chỉ là ACTIVE hoặc INACTIVE.");
        var nodes = await wbs.NodesAsync(projectId);
        var node = nodes.FirstOrDefault(n => n.Id == id) ?? throw new NotFoundException("Hạng mục WBS", id);
        if (status == "ACTIVE" && node.ParentId is { } p && nodes.First(n => n.Id == p).Status != "ACTIVE")
            throw new BusinessRuleException("PARENT_INACTIVE", "Hạng mục cha đang ngừng sử dụng – dùng lại hạng mục cha trước.");
        var ids = status == "ACTIVE" ? [id] : Descendants(nodes, id);
        await db.InTransactionAsync(async () =>
        {
            await wbs.SetStatusAsync(projectId, ids, status, me.UserId);
            await construction.RecomputeAsync(projectId); // M-10: a stopped branch leaves (and a resumed one re-enters) the progress weighting
            await audit.WriteAsync(status == "ACTIVE" ? "ACTIVATE" : "DEACTIVATE", "prj.WbsItem", id, new { node.Status }, new { status, ids });
        });
        return await construction.BuildProgressAsync(projectId);
    }

    private static List<long> Descendants(IReadOnlyList<WbsNode> nodes, long id)
    {
        var kids = nodes.ToLookup(n => n.ParentId);
        var result = new List<long>();
        var stack = new Stack<long>([id]);
        while (stack.Count > 0 && result.Count <= nodes.Count)
        {
            var x = stack.Pop();
            result.Add(x);
            foreach (var k in kids[x]) stack.Push(k.Id);
        }
        return result;
    }

    // ------------------------------------------------------------------ insert a tree (copy, template, BOQ)
    private sealed record NewNode(string Key, string? ParentKey, string Code, string Name, string? NodeType, string? Description, int SortOrder, decimal Weight,
        bool IsMilestone);

    /// <summary>Inserts nodes (parents before children) under <paramref name="targetParentId"/>. Every code must be new in the project.</summary>
    private async Task<int> InsertTreeAsync(long projectId, IReadOnlyList<NewNode> nodes, string? prefix, long? targetParentId)
    {
        if (nodes.Count == 0) throw new BusinessRuleException("NOTHING_TO_COPY", "Nguồn không có hạng mục nào để tạo WBS.");
        prefix = string.IsNullOrWhiteSpace(prefix) ? "" : prefix.Trim().ToUpperInvariant();
        if (prefix.Length > 20) throw ValidationException.For("codePrefix", "Tiền tố mã tối đa 20 ký tự.");
        await repo.WbsRowsAsync(projectId, forUpdate: true);
        var existing = await wbs.NodesAsync(projectId);
        var baseLevel = 0;
        if (targetParentId is { } tp)
        {
            var parent = existing.FirstOrDefault(n => n.Id == tp) ?? throw ValidationException.For("targetParentId", "Hạng mục cha không thuộc dự án.");
            if (parent.Status != "ACTIVE") throw ValidationException.For("targetParentId", "Hạng mục cha đang ngừng sử dụng.");
            if (await repo.WbsLiveEntryCountAsync(tp) > 0) throw ValidationException.For("targetParentId", "Hạng mục cha đã có báo cáo tiến độ – không thêm hạng mục con.");
            baseLevel = parent.Level;
        }
        var byKey = nodes.ToDictionary(n => n.Key);
        int Depth(NewNode n)
        {
            var d = 1;
            for (var p = n.ParentKey; p is not null && byKey.TryGetValue(p, out var pn); p = pn.ParentKey) if (++d > MaxLevels + 1) break;
            return d;
        }
        if (nodes.Max(Depth) + baseLevel > MaxLevels) throw new BusinessRuleException("WBS_TOO_DEEP", $"Cây sau khi chép vượt {MaxLevels} cấp.");
        var taken = existing.Select(n => n.WbsCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var codes = nodes.Select(n => (prefix + n.Code).ToUpperInvariant()).ToList();
        var clash = codes.Where(taken.Contains).Concat(codes.GroupBy(c => c).Where(g => g.Count() > 1).Select(g => g.Key)).Distinct().Take(10).ToList();
        if (clash.Count > 0)
            throw new ConflictException($"Mã đã có trong dự án: {string.Join(", ", clash)}. Dùng tiền tố mã để tránh trùng.", "DUPLICATE_CODE");
        if (codes.Any(c => c.Length > 50)) throw ValidationException.For("codePrefix", "Mã WBS sau khi thêm tiền tố vượt 50 ký tự.");

        var ids = new Dictionary<string, long>();
        var ordered = nodes.OrderBy(Depth).ToList();
        foreach (var n in ordered)
        {
            var parentId = n.ParentKey is not null && ids.TryGetValue(n.ParentKey, out var pid) ? pid : targetParentId;
            var input = new WbsInput(parentId, (prefix + n.Code).ToUpperInvariant(), n.Name.Length > 255 ? n.Name[..255] : n.Name, n.SortOrder, null, null,
                n.Weight, null, n.IsMilestone, n.NodeType, n.Description);
            ids[n.Key] = await repo.InsertWbsAsync(me.TenantId, projectId, baseLevel + Depth(n), input, me.UserId);
        }
        await construction.RecomputeAsync(projectId);
        return ids.Count;
    }

    /// <summary>Copies the WBS of another project the user can see, or a company template. Dates, progress, responsible people and documents are not copied.</summary>
    public async Task<WbsBuildResult> CopyAsync(long projectId, WbsCopyInput input)
    {
        await OpenAsync(projectId);
        if ((input.SourceProjectId is null) == (input.TemplateId is null)) throw ValidationException.For("sourceProjectId", "Chọn một dự án nguồn hoặc một mẫu WBS.");
        List<NewNode> nodes;
        object source;
        if (input.SourceProjectId is { } src)
        {
            if (src == projectId) throw ValidationException.For("sourceProjectId", "Chọn dự án khác.");
            await construction.ProjectAccessAsync(src, Permissions.Project.View);
            nodes = (await wbs.NodesAsync(src)).Select(n => new NewNode(n.Id.ToString(CultureInfo.InvariantCulture),
                n.ParentId?.ToString(CultureInfo.InvariantCulture), n.WbsCode, n.WbsName, n.NodeType, n.Description, n.SortOrder, n.Weight, n.IsMilestone)).ToList();
            source = new { sourceProjectId = src };
        }
        else
        {
            var t = await wbs.TemplateAsync(me.TenantId, me.CompanyId, input.TemplateId!.Value) ?? throw new NotFoundException("Mẫu WBS", input.TemplateId);
            nodes = (await wbs.TemplateItemsAsync(t.Id)).Select(n => new NewNode(n.Id.ToString(CultureInfo.InvariantCulture),
                n.ParentItemId?.ToString(CultureInfo.InvariantCulture), n.WbsCode, n.WbsName, n.NodeType, n.Description, n.SortOrder, n.Weight, n.IsMilestone)).ToList();
            source = new { templateId = t.Id, t.TemplateCode };
        }
        var created = await db.InTransactionAsync(async () =>
        {
            var c = await InsertTreeAsync(projectId, nodes, input.CodePrefix, input.TargetParentId);
            await audit.WriteAsync("COPY", "prj.WbsItem", projectId, source, new { created = c, input.CodePrefix, input.TargetParentId });
            return c;
        });
        return new WbsBuildResult(created, await construction.BuildProgressAsync(projectId));
    }

    /// <summary>Creates WBS items from the sections and work lines of a BOQ of the project (code = BOQ item number). The BOQ itself is not changed.</summary>
    public async Task<WbsBuildResult> FromBoqAsync(long projectId, WbsFromBoqInput input)
    {
        await OpenAsync(projectId);
        var boq = await wbs.BoqAsync(me.TenantId, input.BoqId);
        if (boq is not { } b || b.ProjectId != projectId || b.CompanyId != me.CompanyId) throw ValidationException.For("boqId", "BOQ không thuộc dự án.");
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqView);
        var lines = (await wbs.BoqLinesAsync(input.BoqId)).Where(l => l.ItemType is "SECTION" or "WORK").ToList();
        var keep = lines.Select(l => l.Id).ToHashSet();
        // a line whose parent is not a section / work line hangs on its nearest kept ancestor
        var all = (await wbs.BoqLinesAsync(input.BoqId)).ToDictionary(l => l.Id);
        string? ParentKey(BoqLineForWbs l)
        {
            for (var p = l.ParentItemId; p is { } pv && all.TryGetValue(pv, out var pl); p = pl.ParentItemId)
                if (keep.Contains(pv)) return pv.ToString(CultureInfo.InvariantCulture);
            return null;
        }
        var nodes = lines.Select(l => new NewNode(l.Id.ToString(CultureInfo.InvariantCulture), ParentKey(l), NormalizeCode(l.ItemNo), l.Description.Trim(),
            l.ItemType == "SECTION" ? "Hạng mục" : "Công việc", null, l.SortOrder, 1, false)).ToList();
        var created = await db.InTransactionAsync(async () =>
        {
            var c = await InsertTreeAsync(projectId, nodes, input.CodePrefix, input.TargetParentId);
            await audit.WriteAsync("FROM_BOQ", "prj.WbsItem", projectId, new { input.BoqId }, new { created = c, input.CodePrefix });
            return c;
        });
        return new WbsBuildResult(created, await construction.BuildProgressAsync(projectId));
    }

    private static string NormalizeCode(string raw)
    {
        var s = new string(raw.Trim().ToUpperInvariant().Select(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_' ? ch : '-').ToArray()).Trim('-');
        return s.Length == 0 ? "X" : s.Length > 50 ? s[..50] : s;
    }

    // ------------------------------------------------------------------ Excel
    public static readonly string[] ExcelHeaders =
        ["Mã WBS", "Mã cha", "Tên hạng mục", "Loại nút", "Mô tả", "Thứ tự", "Trọng số", "Bắt đầu KH", "Kết thúc KH", "Mốc (Có/Không)", "Trạng thái", "Tiến độ %"];

    public async Task<IReadOnlyList<object?[]>> ExportRowsAsync(long projectId)
    {
        await construction.ProjectAccessAsync(projectId, Permissions.Project.View);
        var nodes = await wbs.NodesAsync(projectId);
        var codeOf = nodes.ToDictionary(n => n.Id, n => n.WbsCode);
        return TreeOrder(nodes).Select(n => new object?[]
        {
            n.WbsCode, n.ParentId is { } p ? codeOf[p] : null, n.WbsName, n.NodeType, n.Description, n.SortOrder.ToString(CultureInfo.InvariantCulture),
            // text cells: a reader gets back exactly what was written (no number / date format guessing)
            n.Weight.ToString("0.####", CultureInfo.InvariantCulture), n.PlannedStart?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            n.PlannedEnd?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), n.IsMilestone ? "Có" : "Không", n.Status == "ACTIVE" ? "Đang dùng" : "Ngừng",
            n.ProgressPercent.ToString("0.##", CultureInfo.InvariantCulture),
        }).ToList();
    }

    internal static List<WbsNode> TreeOrder(IReadOnlyList<WbsNode> nodes)
    {
        var ids = nodes.Select(n => n.Id).ToHashSet();
        var kids = nodes.ToLookup(n => n.ParentId is { } p && ids.Contains(p) ? n.ParentId : null);
        var result = new List<WbsNode>();
        void Walk(long? parent, int guard)
        {
            if (guard > 50) return;
            foreach (var n in kids[parent].OrderBy(x => x.SortOrder).ThenBy(x => x.WbsCode, StringComparer.Ordinal)) { result.Add(n); Walk(n.Id, guard + 1); }
        }
        Walk(null, 0);
        return result;
    }

    /// <summary>
    /// Imports an Excel / CSV file with the export's columns. A new code creates an item (its parent: an existing code or a row above); an existing code
    /// updates name, type, description, order, weight, planned dates and milestone – its parent cannot change here (use move). All rows are checked first;
    /// with <paramref name="apply"/> false, or any error, nothing is written.
    /// </summary>
    public async Task<WbsImportResult> ImportAsync(long projectId, Stream content, string fileName, bool apply)
    {
        await OpenAsync(projectId);
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext is not (".xlsx" or ".xls" or ".csv")) throw ValidationException.For("file", "Chỉ nhận tệp .xlsx, .xls hoặc .csv.");
        IReadOnlyList<SheetTable> tables;
        try { tables = sheets.Read(content, fileName); }
        catch (Exception e) when (e is InvalidDataException or FormatException or IOException or System.Xml.XmlException or InvalidOperationException)
        { throw ValidationException.For("file", "Không đọc được tệp – kiểm tra định dạng."); }
        var table = tables.FirstOrDefault(t => t.Rows.Count > 0) ?? throw ValidationException.For("file", "Tệp không có dữ liệu.");
        var header = table.Rows[0].Select(h => h.Trim()).ToList();
        int Col(string name) => header.FindIndex(h => string.Equals(h, name, StringComparison.OrdinalIgnoreCase));
        int cCode = Col("Mã WBS"), cParent = Col("Mã cha"), cName = Col("Tên hạng mục"), cType = Col("Loại nút"), cDesc = Col("Mô tả"), cSort = Col("Thứ tự"),
            cWeight = Col("Trọng số"), cStart = Col("Bắt đầu KH"), cEnd = Col("Kết thúc KH"), cMile = Col("Mốc (Có/Không)");
        if (cCode < 0 || cName < 0) throw ValidationException.For("file", "Dòng đầu phải có cột \"Mã WBS\" và \"Tên hạng mục\" (dùng tệp xuất làm mẫu).");
        if (table.Rows.Count - 1 > MaxImportRows) throw ValidationException.For("file", $"Tối đa {MaxImportRows:N0} dòng mỗi lần.");

        var errors = new List<WbsImportError>();
        var nodes = await wbs.NodesAsync(projectId);
        var byCode = nodes.ToDictionary(n => n.WbsCode, StringComparer.OrdinalIgnoreCase);
        var newRows = new List<(int Row, string Code, string? Parent, WbsNode Values)>();
        var updates = new List<(WbsNode Old, WbsNode New)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unchanged = 0;
        string Cell(IReadOnlyList<string> r, int c) => c >= 0 && c < r.Count ? r[c].Trim() : "";
        for (var i = 1; i < table.Rows.Count; i++)
        {
            var r = table.Rows[i];
            var rowNo = i + 1;
            if (r.All(string.IsNullOrWhiteSpace)) continue;
            var code = Cell(r, cCode).ToUpperInvariant();
            var name = Cell(r, cName);
            if (code.Length == 0) { errors.Add(new(rowNo, "Thiếu mã WBS.")); continue; }
            if (code.Length > 50) { errors.Add(new(rowNo, $"Mã {code} dài quá 50 ký tự.")); continue; }
            if (!seen.Add(code)) { errors.Add(new(rowNo, $"Mã {code} lặp lại trong tệp.")); continue; }
            if (name.Length == 0 || name.Length > 255) { errors.Add(new(rowNo, "Tên hạng mục bắt buộc, tối đa 255 ký tự.")); continue; }
            var type = Cell(r, cType);
            var desc = Cell(r, cDesc);
            if (type.Length > 30) { errors.Add(new(rowNo, "Loại nút tối đa 30 ký tự.")); continue; }
            if (desc.Length > 1000) { errors.Add(new(rowNo, "Mô tả tối đa 1000 ký tự.")); continue; }
            var sortText = Cell(r, cSort);
            var sort = 0;
            if (sortText.Length > 0 && (!decimal.TryParse(sortText, NumberStyles.Number, CultureInfo.InvariantCulture, out var sd) || sd < 0 || sd > 1_000_000 || sd != Math.Floor(sd)))
            { errors.Add(new(rowNo, "Thứ tự phải là số nguyên ≥ 0.")); continue; }
            else if (sortText.Length > 0) sort = (int)decimal.Parse(sortText, CultureInfo.InvariantCulture);
            var weightText = Cell(r, cWeight);
            decimal weight = 1;
            if (weightText.Length > 0 && (!decimal.TryParse(weightText, NumberStyles.Number, CultureInfo.InvariantCulture, out weight) || weight < 0 || weight > 100000))
            { errors.Add(new(rowNo, "Trọng số phải từ 0 đến 100.000.")); continue; }
            DateOnly? start = null, end = null;
            if (!TryDate(Cell(r, cStart), out start) || !TryDate(Cell(r, cEnd), out end)) { errors.Add(new(rowNo, "Ngày phải dạng yyyy-mm-dd hoặc dd/mm/yyyy.")); continue; }
            if (start is { } s && end is { } e && e < s) { errors.Add(new(rowNo, "Ngày kết thúc trước ngày bắt đầu.")); continue; }
            var mile = Cell(r, cMile).ToLowerInvariant() is "có" or "co" or "x" or "1" or "true" or "yes";
            var parentCode = Cell(r, cParent).ToUpperInvariant();
            var values = new WbsNode(0, null, code, name, type.Length == 0 ? null : type, desc.Length == 0 ? null : desc, 0, sort, start, end,
                Math.Round(weight, 4), 0, "ACTIVE", mile);
            if (byCode.TryGetValue(code, out var old))
            {
                var oldParent = old.ParentId is { } op ? nodes.First(n => n.Id == op).WbsCode : "";
                if (!string.Equals(oldParent, parentCode, StringComparison.OrdinalIgnoreCase))
                { errors.Add(new(rowNo, $"{code}: không đổi mã cha khi nhập Excel – dùng chức năng di chuyển.")); continue; }
                var changed = old with { WbsName = name, NodeType = values.NodeType, Description = values.Description, SortOrder = sort, PlannedStart = start,
                    PlannedEnd = end, Weight = values.Weight, IsMilestone = mile };
                if (changed == old) unchanged++; else updates.Add((old, changed));
            }
            else newRows.Add((rowNo, code, parentCode.Length == 0 ? null : parentCode, values));
        }
        // parents of new rows: an existing item (active, without progress reports) or another new row
        var newCodes = newRows.Select(n => n.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var n in newRows)
        {
            if (n.Parent is null || newCodes.Contains(n.Parent)) continue;
            if (!byCode.TryGetValue(n.Parent, out var p)) { errors.Add(new(n.Row, $"Mã cha {n.Parent} không có trong dự án hoặc trong tệp.")); continue; }
            if (p.Status != "ACTIVE") errors.Add(new(n.Row, $"Mã cha {n.Parent} đang ngừng sử dụng."));
            else if (await repo.WbsLiveEntryCountAsync(p.Id) > 0) errors.Add(new(n.Row, $"Mã cha {n.Parent} đã có báo cáo tiến độ – không thêm hạng mục con."));
        }
        // depth and cycles among new rows
        var newByCode = newRows.ToDictionary(n => n.Code, StringComparer.OrdinalIgnoreCase);
        foreach (var n in newRows)
        {
            var depth = 1;
            var guard = 0;
            string? p = n.Parent;
            while (p is not null && newByCode.TryGetValue(p, out var pn) && guard++ <= MaxLevels) { depth++; p = pn.Parent; }
            if (guard > MaxLevels) { errors.Add(new(n.Row, $"{n.Code}: mã cha vòng lặp.")); continue; }
            if (p is not null && byCode.TryGetValue(p, out var ex)) depth += ex.Level;
            if (depth > MaxLevels) errors.Add(new(n.Row, $"{n.Code}: vượt {MaxLevels} cấp."));
        }
        errors = errors.OrderBy(e => e.Row).ToList();
        if (!apply || errors.Count > 0) return new WbsImportResult(false, newRows.Count, updates.Count, unchanged, errors.Take(200).ToList(), null);
        // D6-03: an import must not move dates frozen in the approved baseline when the company requires a Change Request
        await scheduleGuard.EnsureDatesMayChangeAsync(projectId, updates.Select(u => (u.Old.Id, u.New.PlannedStart, u.New.PlannedEnd)).ToList());

        await db.InTransactionAsync(async () =>
        {
            await repo.WbsRowsAsync(projectId, forUpdate: true);
            foreach (var (old, @new) in updates) await wbs.UpdateAttributesAsync(old.Id, @new, me.UserId);
            var ids = byCode.ToDictionary(k => k.Key, k => k.Value.Id, StringComparer.OrdinalIgnoreCase);
            var pending = newRows.ToList();
            while (pending.Count > 0)
            {
                var ready = pending.Where(n => n.Parent is null || ids.ContainsKey(n.Parent)).ToList();
                if (ready.Count == 0) throw new BusinessRuleException("WBS_IMPORT_CYCLE", "Mã cha trong tệp tạo vòng lặp.");
                foreach (var n in ready)
                {
                    long? parentId = n.Parent is null ? null : ids[n.Parent];
                    var v = n.Values;
                    ids[n.Code] = await repo.InsertWbsAsync(me.TenantId, projectId, 1, new WbsInput(parentId, n.Code, v.WbsName, v.SortOrder, v.PlannedStart,
                        v.PlannedEnd, v.Weight, null, v.IsMilestone, v.NodeType, v.Description), me.UserId);
                    pending.Remove(n);
                }
            }
            await repo.RelevelWbsAsync(projectId);
            await construction.RecomputeAsync(projectId);
            await audit.WriteAsync("IMPORT", "prj.WbsItem", projectId, null, new { fileName = Path.GetFileName(fileName), created = newRows.Count, updated = updates.Count });
        });
        return new WbsImportResult(true, newRows.Count, updates.Count, unchanged, [], await construction.BuildProgressAsync(projectId));
    }

    private static bool TryDate(string text, out DateOnly? value)
    {
        value = null;
        if (text.Length == 0) return true;
        var t = text.Length > 10 && text[10] == ' ' ? text[..10] : text;
        if (DateOnly.TryParseExact(t, ["yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) { value = d; return true; }
        return false;
    }

    // ------------------------------------------------------------------ templates (company)
    public async Task<IReadOnlyList<WbsTemplateDto>> TemplatesAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Construction.WbsManage);
        return await wbs.TemplatesAsync(me.TenantId, me.CompanyId);
    }

    public async Task<WbsTemplateDetail> TemplateAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Construction.WbsManage);
        var t = await wbs.TemplateAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Mẫu WBS", id);
        return new WbsTemplateDetail(t, await wbs.TemplateItemsAsync(id));
    }

    /// <summary>Saves the current WBS of a project (active items only) as a company template.</summary>
    public async Task<WbsTemplateDetail> SaveTemplateAsync(long projectId, WbsTemplateInput input)
    {
        await construction.ProjectAccessAsync(projectId, Permissions.Construction.WbsManage);
        var code = AdminService.NormalizeCode(input.TemplateCode, "templateCode");
        var name = AdminService.Required(input.TemplateName, "templateName");
        if (name.Length > 255) throw ValidationException.For("templateName", "Tên mẫu tối đa 255 ký tự.");
        var description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        if (description is { Length: > 1000 }) throw ValidationException.For("description", "Mô tả tối đa 1000 ký tự.");
        var all = await wbs.NodesAsync(projectId);
        // an inactive item takes its branch out of the template
        var inactive = all.Where(n => n.Status != "ACTIVE").SelectMany(n => Descendants(all, n.Id)).ToHashSet();
        var nodes = TreeOrder(all).Where(n => !inactive.Contains(n.Id)).ToList();
        if (nodes.Count == 0) throw new BusinessRuleException("NOTHING_TO_COPY", "Dự án chưa có hạng mục WBS đang dùng.");
        var id = await db.InTransactionAsync(async () =>
        {
            if (await wbs.TemplateCodeTakenAsync(me.CompanyId, code)) throw ValidationException.For("templateCode", "Mã mẫu đã tồn tại.");
            var tid = await wbs.InsertTemplateAsync(me.TenantId, me.CompanyId, new WbsTemplateInput(code, name, description), nodes.Count, me.UserId);
            var map = new Dictionary<long, long>();
            foreach (var n in nodes) map[n.Id] = await wbs.InsertTemplateItemAsync(tid, n.ParentId is { } p ? map[p] : null, n);
            await audit.WriteAsync("CREATE", "prj.WbsTemplate", tid, null, new { code, name, fromProject = projectId, items = nodes.Count });
            return tid;
        });
        return await TemplateAsync(id);
    }

    public async Task DeleteTemplateAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Construction.WbsManage);
        var t = await wbs.TemplateAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Mẫu WBS", id);
        await db.InTransactionAsync(async () =>
        {
            await wbs.DeleteTemplateAsync(id, me.UserId);
            await audit.WriteAsync("DELETE", "prj.WbsTemplate", id, t, null);
        });
    }

    // ------------------------------------------------------------------ baselines (WBS versions)
    public async Task<IReadOnlyList<WbsBaselineDto>> BaselinesAsync(long projectId)
    {
        await construction.ProjectAccessAsync(projectId, Permissions.Project.View);
        return await wbs.BaselinesAsync(projectId);
    }

    /// <summary>Freezes the current WBS as the next version. The live tree keeps changing; versions never change.</summary>
    public async Task<WbsBaselineDto> CreateBaselineAsync(long projectId, WbsBaselineInput input)
    {
        await construction.ProjectAccessAsync(projectId, Permissions.Construction.WbsManage);
        var name = AdminService.Required(input.BaselineName, "baselineName");
        if (name.Length > 255) throw ValidationException.For("baselineName", "Tên phiên bản tối đa 255 ký tự.");
        var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        if (note is { Length: > 1000 }) throw ValidationException.For("note", "Ghi chú tối đa 1000 ký tự.");
        var id = await db.InTransactionAsync(async () =>
        {
            await repo.WbsRowsAsync(projectId, forUpdate: true);
            var progress = (await construction.BuildProgressAsync(projectId)).ProgressPercent;
            var bid = await wbs.InsertBaselineAsync(me.TenantId, projectId, new WbsBaselineInput(name, note), progress, me.UserId);
            await audit.WriteAsync("CREATE", "prj.WbsBaseline", bid, null, new { projectId, name });
            return bid;
        });
        return (await wbs.BaselineAsync(projectId, id))!;
    }

    public async Task<WbsCompareResult> CompareAsync(long projectId, long baselineId)
    {
        await construction.ProjectAccessAsync(projectId, Permissions.Project.View);
        var b = await wbs.BaselineAsync(projectId, baselineId) ?? throw new NotFoundException("Phiên bản WBS", baselineId);
        var old = (await wbs.BaselineNodesAsync(baselineId)).ToDictionary(n => n.Id);
        var now = await wbs.NodesAsync(projectId);
        var nowById = now.ToDictionary(n => n.Id);
        var lines = new List<WbsCompareLine>();
        foreach (var n in TreeOrder(now))
        {
            if (!old.TryGetValue(n.Id, out var o)) { lines.Add(new(n.Id, n.WbsCode, n.WbsName, "ADDED", [], null, n)); continue; }
            var f = Diff(o, n);
            lines.Add(new(n.Id, n.WbsCode, n.WbsName, f.Count > 0 ? "CHANGED" : "SAME", f, o, n));
        }
        foreach (var o in TreeOrder(old.Values.ToList()).Where(o => !nowById.ContainsKey(o.Id)))
            lines.Add(new(o.Id, o.WbsCode, o.WbsName, "REMOVED", [], o, null));
        return new WbsCompareResult(b, lines.Count(l => l.Change == "ADDED"), lines.Count(l => l.Change == "REMOVED"), lines.Count(l => l.Change == "CHANGED"), lines);
    }

    private static List<string> Diff(WbsNode a, WbsNode b)
    {
        var f = new List<string>();
        if (a.WbsCode != b.WbsCode) f.Add("wbsCode");
        if (a.WbsName != b.WbsName) f.Add("wbsName");
        if (a.ParentId != b.ParentId) f.Add("parentId");
        if (a.NodeType != b.NodeType) f.Add("nodeType");
        if (a.SortOrder != b.SortOrder) f.Add("sortOrder");
        if (a.PlannedStart != b.PlannedStart) f.Add("plannedStart");
        if (a.PlannedEnd != b.PlannedEnd) f.Add("plannedEnd");
        if (a.Weight != b.Weight) f.Add("weight");
        if (a.Status != b.Status) f.Add("status");
        if (a.IsMilestone != b.IsMilestone) f.Add("isMilestone");
        if (a.ProgressPercent != b.ProgressPercent) f.Add("progressPercent");
        return f;
    }
}
