using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.BusinessConfig;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Quality;

// Đợt 6 – D6-05 (docs/conbase-audit/06_PROJECT_RESOURCES.md §3.4, BAD-030 điểm 3): kế hoạch kiểm tra và thử nghiệm (ITP) / điểm dừng (V127).
// Kết quả của một bước kiểm được ghi bằng phiếu kiểm tra chất lượng sẵn có (ops.QualityInspection.ItpItemId) – không có bảng phiếu kiểm thứ hai.
// Báo cáo tiến độ / biên bản nghiệm thu của hạng mục WBS còn bước kiểm chưa đạt: cảnh báo hoặc chặn theo cài đặt công ty quality.itpEnforcement
// (NONE / WARN mặc định / BLOCK). Chặn chỉ áp cho điểm dừng HOLD; WITNESS / REVIEW chưa đạt luôn chỉ là cảnh báo.
// Phiếu kiểm tra FAIL → gợi ý lập NCR (không tự lập – người dùng xác nhận qua API lập NCR sẵn có; quy trình NCR không đổi, BAD-P29 chưa quyết).

// ---- values ------------------------------------------------------------------------------------------------------------------------------

public static class ItpValues
{
    public const string Draft = "DRAFT", Active = "ACTIVE", Inactive = "INACTIVE";
    public const string Hold = "HOLD", Witness = "WITNESS", Review = "REVIEW";
    public static readonly string[] PointTypes = [Hold, Witness, Review];

    /// <summary>Cài đặt công ty (core.Setting, cấp công ty; thiếu thì theo cấp tenant; thiếu nữa thì WARN – BAD-030).</summary>
    public const string SettingKey = "quality.itpEnforcement";
    public const string None = "NONE", Warn = "WARN", Block = "BLOCK";
    public static readonly string[] Enforcements = [None, Warn, Block];
    public const string DefaultEnforcement = Warn;

    /// <summary>Trạng thái một bước kiểm trên một hạng mục WBS.</summary>
    public const string Passed = "PASSED", Failed = "FAILED", Pending = "PENDING", NotInspected = "NOT_INSPECTED";

    public const string PlanEntity = "qa.InspectionTestPlan";
    public const int MaxItems = 100;

    public static string PointName(string type) => type switch { Hold => "điểm dừng", Witness => "điểm chứng kiến", _ => "điểm xem xét hồ sơ" };

    public static string? ParseEnforcement(string? value)
    {
        var v = (value ?? "").Trim().ToUpperInvariant();
        return Enforcements.Contains(v) ? v : null;
    }
}

// ---- DTOs / inputs -----------------------------------------------------------------------------------------------------------------------

public sealed record ItpItemDto(long Id, int SeqNo, string StepName, string? AcceptanceCriteria, string PointType, string? Parties, decimal ProgressGate);

public sealed record ItpPlanListItem(long Id, long? ProjectId, string? ProjectCode, long? WbsItemId, string? WbsCode, string? WbsName, string? WorkType,
    string PlanCode, string PlanName, string Status, DateTime? ActivatedAt, int ItemCount, int HoldCount, DateTime UpdatedAt);

public sealed record ItpPlanDto(long Id, long? ProjectId, string? ProjectCode, long? WbsItemId, string? WbsCode, string? WbsName, string? WorkType,
    string PlanCode, string PlanName, string? Description, string Status, DateTime? ActivatedAt, string RowVersion, IReadOnlyList<ItpItemDto> Items,
    bool CanManage);

public sealed record ItpItemInput(long? Id, int SeqNo, string StepName, string? AcceptanceCriteria, string PointType, string? Parties, decimal? ProgressGate);

/// <param name="ProjectId">Null = ITP dùng chung cả công ty theo loại công việc (bắt buộc <paramref name="WorkType"/>).</param>
/// <param name="WorkType">Loại công việc = nhãn loại nút WBS (prj.WbsItem.NodeType), so khớp không phân biệt hoa thường.</param>
public sealed record ItpPlanInput(long? ProjectId, long? WbsItemId, string? WorkType, string PlanCode, string PlanName, string? Description,
    IReadOnlyList<ItpItemInput>? Items, string? RowVersion = null);

public sealed record ItpStatusInput(string? RowVersion);

/// <summary>Một bước kiểm áp cho một hạng mục WBS (cấp cuối) cùng bằng chứng gần nhất (phiếu kiểm tra trên hạng mục hoặc hạng mục cha).</summary>
public sealed record HoldPointStatus(long ItpItemId, long PlanId, string PlanCode, string PlanName, int SeqNo, string StepName, string PointType,
    string? Parties, decimal ProgressGate, long WbsItemId, string WbsCode, string WbsName, string State, long? InspectionId, string? InspectionNo,
    DateOnly? InspectionDate, string? Result);

/// <summary>
/// Kết quả kiểm một chứng từ: <paramref name="Open"/> = bước kiểm chưa đạt áp cho chứng từ (rỗng khi NONE); <paramref name="Blocked"/> = BLOCK và còn điểm dừng HOLD.
/// </summary>
public sealed record HoldPointCheck(string Enforcement, bool Blocked, IReadOnlyList<HoldPointStatus> Open)
{
    public static readonly HoldPointCheck Empty = new(ItpValues.None, false, []);
}

public sealed record ItpSettingsDto(string ItpEnforcement, string Source, bool CanManage);
public sealed record ItpSettingsInput(string ItpEnforcement);

/// <summary>
/// Gợi ý lập NCR cho phiếu kiểm tra không đạt – chỉ là dữ liệu điền sẵn; NCR chỉ được lập khi người dùng gửi API lập NCR sẵn có
/// (POST /api/projects/{projectId}/ncrs). <paramref name="Suggested"/> false: phiếu chưa FAIL hoặc đã có NCR đang mở (<paramref name="Reason"/>).
/// </summary>
public sealed record NcrSuggestion(bool Suggested, string? Reason, long InspectionId, string InspectionNo, long ProjectId, long? WbsItemId, string? WbsCode,
    long? ItpItemId, string? StepName, string? PointType, string Description, string Severity, IReadOnlyList<string> OpenNcrNos);

// ---- rows / repository -------------------------------------------------------------------------------------------------------------------

public sealed record ItpPlanRow(long Id, long CompanyId, long? ProjectId, string? ProjectCode, long? WbsItemId, string? WbsCode, string? WbsName,
    string? WorkType, string PlanCode, string PlanName, string? Description, string Status, DateTime? ActivatedAt, DateTime UpdatedAt, string RowVersion);
public sealed record ItpItemRow(long Id, long PlanId, int SeqNo, string StepName, string? AcceptanceCriteria, string PointType, string? Parties,
    decimal ProgressGate);
public sealed record ItpWbsRow(long Id, long? ParentId, string WbsCode, string WbsName, string? NodeType, string Status);
public sealed record ItpEvidenceRow(long InspectionId, long ItpItemId, long WbsItemId, string InspectionNo, DateOnly InspectionDate, string Status, string Result);
public sealed record ItpInspectionRow(long Id, long ProjectId, string InspectionNo, long? WbsItemId, string? WbsCode, string Status, string Result,
    string? Findings, long? ItpItemId, string? StepName, string? PointType, string? PlanCode);

public interface IItpRepository
{
    /// <summary>ITP của công ty: của dự án <paramref name="projectId"/> (null = mọi dự án) và / hoặc dùng chung; <paramref name="activeOnly"/>: chỉ ACTIVE.</summary>
    Task<IReadOnlyList<ItpPlanRow>> PlansAsync(long tenantId, long companyId, long? projectId, bool includeCompanyWide, bool includeProjects, bool activeOnly);
    Task<ItpPlanRow?> PlanAsync(long tenantId, long companyId, long id);
    Task<IReadOnlyList<ItpItemRow>> ItemsAsync(IReadOnlyCollection<long> planIds);
    Task<bool> PlanCodeExistsAsync(long companyId, string code, long? exceptId);
    Task<long> InsertPlanAsync(long tenantId, long companyId, ItpPlanInput p, long userId);
    Task<bool> UpdatePlanAsync(long id, ItpPlanInput p, byte[] rowVersion, long userId);
    Task<bool> SetPlanStatusAsync(long id, string from, string to, byte[] rowVersion, long userId);
    Task<bool> DeletePlanAsync(long id, byte[] rowVersion, long userId);
    Task InsertItemAsync(long tenantId, long planId, ItpItemInput i, long userId);
    Task UpdateItemAsync(long id, ItpItemInput i, long userId);
    Task SoftDeleteItemAsync(long id, long userId);
    Task<IReadOnlyList<ItpWbsRow>> WbsAsync(long projectId);
    Task<IReadOnlyList<ItpEvidenceRow>> EvidenceAsync(long projectId);
    Task<ItpInspectionRow?> InspectionAsync(long tenantId, long companyId, long id);
    Task<IReadOnlyList<string>> OpenNcrNosAsync(long inspectionId);
    Task LinkInspectionAsync(long inspectionId, long itpItemId);
    /// <summary>Thời điểm lập chứng từ (ops.ProgressEntry / acp.Acceptance) – null khi không có.</summary>
    Task<DateTime?> ProgressCreatedAtAsync(long progressEntryId);
    Task<DateTime?> AcceptanceCreatedAtAsync(long acceptanceId);
}

// ---- pure engine (unit tested) -----------------------------------------------------------------------------------------------------------

/// <summary>
/// Bước kiểm nào áp cho hạng mục WBS nào và đã đạt chưa.
/// <list type="bullet">
/// <item>ITP dùng chung (ProjectId null): áp cho hạng mục có loại nút (NodeType) = WorkType.</item>
/// <item>ITP của dự án: áp cho hạng mục là WbsItemId hoặc nằm dưới nó (nếu có), và có loại nút = WorkType (nếu có).</item>
/// <item>Trạng thái: phiếu kiểm tra hoàn tất (DONE) gần nhất (ngày, rồi số phiếu) của bước kiểm trên hạng mục hoặc một hạng mục cha – PASS / CONDITIONAL → PASSED,
/// FAIL → FAILED; chỉ có phiếu nháp → PENDING; không có phiếu → NOT_INSPECTED.</item>
/// <item>Một chứng từ xét bước kiểm của ITP đã áp dụng (ActivatedAt) trước khi chứng từ được lập; báo cáo tiến độ chỉ xét bước có ProgressGate ≤ tiến độ báo cáo.</item>
/// </list>
/// </summary>
public static class HoldPointEngine
{
    public static bool SameType(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    public sealed class Tree
    {
        private readonly Dictionary<long, ItpWbsRow> byId;
        private readonly HashSet<long> parents;
        private readonly Dictionary<long, List<long>> children;

        public Tree(IReadOnlyList<ItpWbsRow> rows)
        {
            byId = rows.ToDictionary(r => r.Id);
            parents = rows.Where(r => r.ParentId is not null).Select(r => r.ParentId!.Value).ToHashSet();
            children = rows.Where(r => r.ParentId is not null).GroupBy(r => r.ParentId!.Value).ToDictionary(g => g.Key, g => g.Select(r => r.Id).ToList());
        }

        public ItpWbsRow? this[long id] => byId.GetValueOrDefault(id);
        public bool IsLeaf(long id) => !parents.Contains(id);

        /// <summary>The item itself first, then its parents up to the root.</summary>
        public IReadOnlyList<long> SelfAndAncestors(long id)
        {
            var list = new List<long>();
            for (long? x = id; x is { } v && byId.TryGetValue(v, out var r) && list.Count < 64; x = r.ParentId) list.Add(v);
            return list;
        }

        /// <summary>Leaf items under (or equal to) <paramref name="id"/>; inactive leaves are left out unless the item itself was asked for.</summary>
        public IReadOnlyList<long> Leaves(long id)
        {
            if (!byId.ContainsKey(id)) return [];
            if (IsLeaf(id)) return [id];
            var result = new List<long>();
            var stack = new Stack<long>([id]);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                if (!children.TryGetValue(n, out var kids)) { if (byId[n].Status == "ACTIVE") result.Add(n); continue; }
                foreach (var k in kids) stack.Push(k);
            }
            return result;
        }

        public IEnumerable<ItpWbsRow> All => byId.Values;
    }

    public static bool Applies(ItpPlanRow plan, ItpWbsRow wbs, Tree tree)
    {
        if (plan.ProjectId is null) return SameType(plan.WorkType, wbs.NodeType);
        if (plan.WbsItemId is { } root && !tree.SelfAndAncestors(wbs.Id).Contains(root)) return false;
        return plan.WorkType is null || SameType(plan.WorkType, wbs.NodeType);
    }

    /// <summary>Statuses of every step of the plans for each target item (targets = leaf items; parents are expanded by the caller).</summary>
    public static IReadOnlyList<HoldPointStatus> Statuses(IReadOnlyList<ItpPlanRow> plans, IReadOnlyList<ItpItemRow> items, Tree tree,
        IReadOnlyList<ItpEvidenceRow> evidence, IEnumerable<long> targets)
    {
        var itemsByPlan = items.GroupBy(i => i.PlanId).ToDictionary(g => g.Key, g => g.OrderBy(i => i.SeqNo).ToList());
        var byItem = evidence.GroupBy(e => e.ItpItemId).ToDictionary(g => g.Key, g => g.ToList());
        var result = new List<HoldPointStatus>();
        foreach (var target in targets.Distinct())
        {
            if (tree[target] is not { } w) continue;
            var lineage = tree.SelfAndAncestors(target).ToHashSet();
            foreach (var plan in plans.Where(p => Applies(p, w, tree)).OrderBy(p => p.PlanCode, StringComparer.Ordinal))
            {
                foreach (var step in itemsByPlan.GetValueOrDefault(plan.Id) ?? [])
                {
                    var ev = (byItem.GetValueOrDefault(step.Id) ?? []).Where(e => lineage.Contains(e.WbsItemId)).ToList();
                    var done = ev.Where(e => e.Status == "DONE").OrderByDescending(e => e.InspectionDate).ThenByDescending(e => e.InspectionId).FirstOrDefault();
                    var shown = done ?? ev.OrderByDescending(e => e.InspectionDate).ThenByDescending(e => e.InspectionId).FirstOrDefault();
                    var state = done is not null ? (done.Result is "PASS" or "CONDITIONAL" ? ItpValues.Passed : ItpValues.Failed)
                        : shown is not null ? ItpValues.Pending : ItpValues.NotInspected;
                    result.Add(new HoldPointStatus(step.Id, plan.Id, plan.PlanCode, plan.PlanName, step.SeqNo, step.StepName, step.PointType, step.Parties,
                        step.ProgressGate, w.Id, w.WbsCode, w.WbsName, state, shown?.InspectionId, shown?.InspectionNo, shown?.InspectionDate,
                        done?.Result));
                }
            }
        }
        return result;
    }

    /// <summary>
    /// The steps a document must respect: not passed, of a plan active when the document was made (<paramref name="documentCreatedAt"/>), and – for a
    /// progress report (<paramref name="progressPercent"/> given) – gated at or below the reported cumulative progress.
    /// </summary>
    public static HoldPointCheck Check(string enforcement, IReadOnlyList<ItpPlanRow> plans, IReadOnlyList<HoldPointStatus> statuses, decimal? progressPercent,
        DateTime documentCreatedAt)
    {
        if (enforcement == ItpValues.None) return HoldPointCheck.Empty;
        var activeAt = plans.ToDictionary(p => p.Id, p => p.ActivatedAt);
        var open = statuses.Where(s => s.State != ItpValues.Passed
                && activeAt.GetValueOrDefault(s.PlanId) is { } at && at <= documentCreatedAt
                && (progressPercent is not { } pct || pct >= s.ProgressGate))
            .ToList();
        return new HoldPointCheck(enforcement, enforcement == ItpValues.Block && open.Any(s => s.PointType == ItpValues.Hold), open);
    }

    public static string Describe(HoldPointStatus s) =>
        $"{s.PlanCode} bước {s.SeqNo} “{s.StepName}” ({ItpValues.PointName(s.PointType)}, WBS {s.WbsCode}: " + s.State switch
        {
            ItpValues.Failed => "kiểm tra không đạt",
            ItpValues.Pending => "đang kiểm tra",
            _ => "chưa kiểm tra",
        } + ")";
}

// ---- gate used by progress reports, acceptances and inspections ---------------------------------------------------------------------------

/// <summary>
/// Kiểm điểm dừng cho chứng từ khác (báo cáo tiến độ, nghiệm thu) và liên kết phiếu kiểm tra với bước kiểm. Không kiểm quyền – nơi gọi đã kiểm.
/// Công ty là công ty của chứng từ (không phải công ty đang chọn của người duyệt).
/// </summary>
public sealed class HoldPointGate(IItpRepository repo, IBusinessConfigRepository settings, IClock clock)
{
    public async Task<(string Value, string Source)> EnforcementAsync(long tenantId, long companyId)
    {
        var rows = await settings.SettingsAsync(tenantId, companyId, [ItpValues.SettingKey]);
        if (ItpValues.ParseEnforcement(rows.FirstOrDefault(r => r.CompanyId == companyId)?.SettingValue) is { } c) return (c, "COMPANY");
        if (ItpValues.ParseEnforcement(rows.FirstOrDefault(r => r.CompanyId is null)?.SettingValue) is { } t) return (t, "TENANT");
        return (ItpValues.DefaultEnforcement, "DEFAULT");
    }

    private async Task<(IReadOnlyList<ItpPlanRow> Plans, IReadOnlyList<ItpItemRow> Items, HoldPointEngine.Tree Tree, IReadOnlyList<ItpEvidenceRow> Evidence)>
        LoadAsync(long tenantId, long companyId, long projectId, bool activeOnly)
    {
        var plans = await repo.PlansAsync(tenantId, companyId, projectId, includeCompanyWide: true, includeProjects: true, activeOnly);
        if (plans.Count == 0) return (plans, [], new HoldPointEngine.Tree([]), []);
        return (plans, await repo.ItemsAsync(plans.Select(p => p.Id).ToList()), new HoldPointEngine.Tree(await repo.WbsAsync(projectId)),
            await repo.EvidenceAsync(projectId));
    }

    /// <summary>Statuses of the active plans' steps on the leaves under the given items (all the project's leaves when none is given).</summary>
    public async Task<IReadOnlyList<HoldPointStatus>> StatusesAsync(long tenantId, long companyId, long projectId, IReadOnlyCollection<long>? wbsItemIds)
    {
        var (plans, items, tree, evidence) = await LoadAsync(tenantId, companyId, projectId, activeOnly: true);
        if (plans.Count == 0) return [];
        var targets = wbsItemIds is { Count: > 0 } ? wbsItemIds.SelectMany(tree.Leaves) : tree.All.Where(w => tree.IsLeaf(w.Id)).Select(w => w.Id);
        return HoldPointEngine.Statuses(plans, items, tree, evidence, targets);
    }

    /// <summary>A progress report of a (leaf) WBS item at this cumulative progress, made at <paramref name="createdAt"/> (null = now).</summary>
    public async Task<HoldPointCheck> CheckProgressAsync(long tenantId, long companyId, long projectId, long wbsItemId, decimal progressPercent, DateTime? createdAt)
    {
        var (enforcement, _) = await EnforcementAsync(tenantId, companyId);
        if (enforcement == ItpValues.None) return HoldPointCheck.Empty;
        var (plans, items, tree, evidence) = await LoadAsync(tenantId, companyId, projectId, activeOnly: true);
        if (plans.Count == 0) return new HoldPointCheck(enforcement, false, []);
        var statuses = HoldPointEngine.Statuses(plans, items, tree, evidence, tree.Leaves(wbsItemId));
        return HoldPointEngine.Check(enforcement, plans, statuses, progressPercent, createdAt ?? clock.UtcNow);
    }

    /// <summary>An acceptance of these WBS items (children included): every step of the plans, whatever its progress gate.</summary>
    public async Task<HoldPointCheck> CheckWbsAsync(long tenantId, long companyId, long projectId, IEnumerable<long> wbsItemIds, DateTime? createdAt)
    {
        var ids = wbsItemIds.Distinct().ToList();
        if (ids.Count == 0) return HoldPointCheck.Empty;
        var (enforcement, _) = await EnforcementAsync(tenantId, companyId);
        if (enforcement == ItpValues.None) return HoldPointCheck.Empty;
        var (plans, items, tree, evidence) = await LoadAsync(tenantId, companyId, projectId, activeOnly: true);
        if (plans.Count == 0) return new HoldPointCheck(enforcement, false, []);
        var statuses = HoldPointEngine.Statuses(plans, items, tree, evidence, ids.SelectMany(tree.Leaves));
        return HoldPointEngine.Check(enforcement, plans, statuses, null, createdAt ?? clock.UtcNow);
    }

    public static void ThrowIfBlocked(HoldPointCheck check, string what)
    {
        if (!check.Blocked) return;
        var holds = check.Open.Where(s => s.PointType == ItpValues.Hold).ToList();
        throw new BusinessRuleException("ITP_HOLD_POINT_OPEN",
            $"{what} của hạng mục còn điểm dừng (hold point) chưa đạt: {string.Join("; ", holds.Take(10).Select(HoldPointEngine.Describe))}" +
            $"{(holds.Count > 10 ? $" và {holds.Count - 10} điểm khác" : "")}. Công ty đặt chế độ chặn (quality.itpEnforcement = BLOCK) – " +
            "lập phiếu kiểm tra cho bước kiểm và ghi kết quả đạt trước.");
    }

    public async Task EnsureProgressAsync(long tenantId, long companyId, long projectId, long wbsItemId, decimal progressPercent, DateTime? createdAt) =>
        ThrowIfBlocked(await CheckProgressAsync(tenantId, companyId, projectId, wbsItemId, progressPercent, createdAt), "Báo cáo tiến độ");

    public async Task EnsureAcceptanceAsync(long tenantId, long companyId, long projectId, IEnumerable<long> wbsItemIds, DateTime? createdAt) =>
        ThrowIfBlocked(await CheckWbsAsync(tenantId, companyId, projectId, wbsItemIds, createdAt), "Biên bản nghiệm thu");

    public Task<DateTime?> ProgressCreatedAtAsync(long id) => repo.ProgressCreatedAtAsync(id);
    public Task<DateTime?> AcceptanceCreatedAtAsync(long id) => repo.AcceptanceCreatedAtAsync(id);

    /// <summary>
    /// An inspection recorded for an ITP step: the step's plan is ACTIVE, of the company, and applies to the inspection's WBS item (or one of its children,
    /// for a plan on a parent). Work / hold-point / final inspections only.
    /// </summary>
    public async Task ValidateInspectionStepAsync(long tenantId, long companyId, long projectId, string inspectionType, long? wbsItemId, long itpItemId)
    {
        if (inspectionType == "MATERIAL_INCOMING") throw ValidationException.For("itpItemId", "Phiếu kiểm tra vật liệu đầu vào không gắn bước kiểm ITP.");
        if (wbsItemId is not { } w) throw ValidationException.For("wbsItemId", "Chọn hạng mục WBS khi ghi kết quả cho bước kiểm ITP.");
        var plans = await repo.PlansAsync(tenantId, companyId, projectId, includeCompanyWide: true, includeProjects: true, activeOnly: true);
        var items = plans.Count == 0 ? [] : await repo.ItemsAsync(plans.Select(p => p.Id).ToList());
        var step = items.FirstOrDefault(i => i.Id == itpItemId)
            ?? throw ValidationException.For("itpItemId", "Bước kiểm không thuộc ITP đang áp dụng của dự án.");
        var plan = plans.First(p => p.Id == step.PlanId);
        var tree = new HoldPointEngine.Tree(await repo.WbsAsync(projectId));
        if (tree[w] is null || !tree.Leaves(w).Append(w).Any(id => tree[id] is { } row && HoldPointEngine.Applies(plan, row, tree)))
            throw ValidationException.For("itpItemId", $"ITP {plan.PlanCode} không áp cho hạng mục WBS đã chọn.");
    }

    public Task LinkInspectionAsync(long inspectionId, long itpItemId) => repo.LinkInspectionAsync(inspectionId, itpItemId);
}

// ---- service -----------------------------------------------------------------------------------------------------------------------------

/// <summary>
/// ITP theo dự án / WBS / loại công việc. Xem: quyền xem dự án (ITP của dự án) hoặc quản lý chất lượng (ITP dùng chung). Lập / sửa / áp dụng:
/// ops.quality.manage trên dự án; ITP dùng chung cả công ty cần phạm vi toàn bộ dự án. Cài đặt quality.itpEnforcement: core.config.manage.
/// Sửa bước kiểm chỉ khi ITP chưa áp dụng (DRAFT) hoặc đã ngừng (INACTIVE); áp dụng lại ghi nhận thời điểm mới.
/// </summary>
public sealed class ItpService(IItpRepository repo, HoldPointGate gate, IBusinessConfigRepository settings, ICurrentUser me, IAuthorizationService authz,
    IDbSession db, IAuditService audit, Construction.IConstructionRepository projects)
{
    private const string Conflict = "ITP vừa được người khác cập nhật. Tải lại rồi thử lại.";

    private long Company() => me.CompanyId > 0 ? me.CompanyId
        : throw new BusinessRuleException("NO_COMPANY", "Tài khoản chưa được gán công ty nào.");

    private async Task ProjectAsync(long projectId, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        _ = await projects.ProjectAsync(me.TenantId, Company(), projectId) ?? throw new NotFoundException("Dự án", projectId);
        await authz.EnsureProjectAccessAsync(projectId, permission);
    }

    private async Task<bool> CanManageAsync(long? projectId)
    {
        if (!await authz.HasPermissionAsync(Permissions.Construction.QualityManage)) return false;
        if (projectId is null) return (await authz.GetProjectScopeAsync(Permissions.Construction.QualityManage)).CoversCompany(me.CompanyId);
        try { await authz.EnsureProjectAccessAsync(projectId.Value, Permissions.Construction.QualityManage); return true; }
        catch (AppException) { return false; }
    }

    private async Task EnsureManageAsync(long? projectId)
    {
        if (projectId is { } p) { await ProjectAsync(p, Permissions.Construction.QualityManage); return; }
        await authz.EnsurePermissionAsync(Permissions.Construction.QualityManage);
        if (!(await authz.GetProjectScopeAsync(Permissions.Construction.QualityManage)).CoversCompany(me.CompanyId))
            throw new ForbiddenException("ITP dùng chung cả công ty cần quyền quản lý chất lượng trên toàn bộ dự án.");
    }

    private async Task<ItpPlanRow> PlanRowAsync(long id) =>
        await repo.PlanAsync(me.TenantId, Company(), id) ?? throw new NotFoundException("ITP", id);

    private async Task<ItpPlanRow> ReadablePlanAsync(long id)
    {
        var p = await PlanRowAsync(id);
        if (p.ProjectId is { } pid) await ProjectAsync(pid, Permissions.Project.View);
        else await authz.EnsurePermissionAsync(Permissions.Construction.QualityManage);
        return p;
    }

    // ------------------------------------------------------------------ read
    /// <summary>ITP của một dự án (kèm ITP dùng chung áp được cho dự án) hoặc – không có dự án – ITP dùng chung của công ty.</summary>
    public async Task<IReadOnlyList<ItpPlanListItem>> ListAsync(long? projectId)
    {
        if (projectId is { } pid) await ProjectAsync(pid, Permissions.Project.View);
        else await authz.EnsurePermissionAsync(Permissions.Construction.QualityManage);
        var plans = await repo.PlansAsync(me.TenantId, Company(), projectId, includeCompanyWide: true, includeProjects: projectId is not null, activeOnly: false);
        var items = plans.Count == 0 ? [] : await repo.ItemsAsync(plans.Select(p => p.Id).ToList());
        var byPlan = items.GroupBy(i => i.PlanId).ToDictionary(g => g.Key, g => g.ToList());
        return plans.Select(p =>
        {
            var list = byPlan.GetValueOrDefault(p.Id) ?? [];
            return new ItpPlanListItem(p.Id, p.ProjectId, p.ProjectCode, p.WbsItemId, p.WbsCode, p.WbsName, p.WorkType, p.PlanCode, p.PlanName, p.Status,
                p.ActivatedAt, list.Count, list.Count(i => i.PointType == ItpValues.Hold), p.UpdatedAt);
        }).ToList();
    }

    public async Task<ItpPlanDto> GetAsync(long id)
    {
        var p = await ReadablePlanAsync(id);
        return await DtoAsync(p);
    }

    private async Task<ItpPlanDto> DtoAsync(ItpPlanRow p)
    {
        var items = await repo.ItemsAsync([p.Id]);
        return new ItpPlanDto(p.Id, p.ProjectId, p.ProjectCode, p.WbsItemId, p.WbsCode, p.WbsName, p.WorkType, p.PlanCode, p.PlanName, p.Description, p.Status,
            p.ActivatedAt, p.RowVersion,
            items.OrderBy(i => i.SeqNo).Select(i => new ItpItemDto(i.Id, i.SeqNo, i.StepName, i.AcceptanceCriteria, i.PointType, i.Parties, i.ProgressGate)).ToList(),
            await CanManageAsync(p.ProjectId));
    }

    /// <summary>Trạng thái bước kiểm của ITP đang áp dụng trên các hạng mục cấp cuối dưới <paramref name="wbsItemId"/> (cả dự án khi không chọn).</summary>
    public async Task<IReadOnlyList<HoldPointStatus>> StatusAsync(long projectId, long? wbsItemId)
    {
        await ProjectAsync(projectId, Permissions.Project.View);
        if (wbsItemId is { } w && await projects.WbsItemAsync(projectId, w) is null) throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án.");
        return await gate.StatusesAsync(me.TenantId, Company(), projectId, wbsItemId is { } x ? [x] : null);
    }

    /// <summary>
    /// Kiểm trước khi báo cáo tiến độ (giao diện hiển thị cảnh báo): hạng mục ở tiến độ lũy kế này còn bước kiểm chưa đạt? Báo cáo đã lập
    /// (<paramref name="progressEntryId"/>) xét theo thời điểm lập của nó.
    /// </summary>
    public async Task<HoldPointCheck> CheckProgressAsync(long projectId, long wbsItemId, decimal progressPercent, long? progressEntryId)
    {
        await ProjectAsync(projectId, Permissions.Project.View);
        if (await projects.WbsItemAsync(projectId, wbsItemId) is null) throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án.");
        if (progressPercent is < 0 or > 100) throw ValidationException.For("progressPercent", "Tiến độ lũy kế phải từ 0 đến 100%.");
        DateTime? created = null;
        if (progressEntryId is { } pe)
        {
            var row = await projects.ProgressRowAsync(me.TenantId, Company(), pe);
            if (row is null || row.ProjectId != projectId) throw ValidationException.For("progressEntryId", "Báo cáo tiến độ không thuộc dự án.");
            created = await repo.ProgressCreatedAtAsync(pe);
        }
        return await gate.CheckProgressAsync(me.TenantId, Company(), projectId, wbsItemId, progressPercent, created);
    }

    // ------------------------------------------------------------------ write
    private async Task<ItpPlanInput> CleanAsync(ItpPlanInput input, ItpPlanRow? current)
    {
        var projectId = current is not null ? current.ProjectId : input.ProjectId;
        if (current is not null && input.ProjectId != current.ProjectId) throw ValidationException.For("projectId", "Không đổi dự án của ITP.");
        var code = AdminService.Required(input.PlanCode, "planCode", 50).ToUpperInvariant();
        var name = AdminService.Required(input.PlanName, "planName", 255);
        var description = AdminService.Optional(input.Description, "description", 2000);
        var workType = AdminService.Optional(input.WorkType, "workType", 30);
        long? wbs = input.WbsItemId;
        if (projectId is null)
        {
            if (wbs is not null) throw ValidationException.For("wbsItemId", "ITP dùng chung cả công ty không gắn hạng mục WBS – chọn dự án hoặc bỏ hạng mục.");
            if (workType is null) throw ValidationException.For("workType", "ITP dùng chung cả công ty cần loại công việc (loại nút WBS).");
        }
        else
        {
            if (wbs is null && workType is null) throw ValidationException.For("wbsItemId", "Chọn hạng mục WBS hoặc loại công việc mà ITP áp dụng.");
            if (wbs is { } w && await projects.WbsItemAsync(projectId.Value, w) is not { Status: "ACTIVE" })
                throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án hoặc đang ngừng sử dụng.");
        }
        var items = (input.Items ?? []).ToList();
        if (items.Count == 0) throw ValidationException.For("items", "ITP cần ít nhất một bước kiểm.");
        if (items.Count > ItpValues.MaxItems) throw ValidationException.For("items", $"Tối đa {ItpValues.MaxItems} bước kiểm.");
        if (items.Select(i => i.SeqNo).Distinct().Count() != items.Count) throw ValidationException.For("items", "Số thứ tự bước kiểm bị trùng.");
        var clean = new List<ItpItemInput>();
        foreach (var i in items)
        {
            if (i.SeqNo is < 1 or > 9999) throw ValidationException.For("items", "Số thứ tự bước kiểm từ 1 đến 9999.");
            var type = (i.PointType ?? "").Trim().ToUpperInvariant();
            if (!ItpValues.PointTypes.Contains(type)) throw ValidationException.For("items", "Loại điểm kiểm là HOLD, WITNESS hoặc REVIEW.");
            var gatePct = i.ProgressGate ?? 100m;
            if (gatePct is <= 0 or > 100 || decimal.Round(gatePct, 2) != gatePct)
                throw ValidationException.For("items", "Ngưỡng tiến độ phải lớn hơn 0 và không quá 100% (tối đa 2 chữ số thập phân).");
            clean.Add(new ItpItemInput(i.Id, i.SeqNo, AdminService.Required(i.StepName, "stepName", 255), AdminService.Optional(i.AcceptanceCriteria, "acceptanceCriteria", 2000),
                type, AdminService.Optional(i.Parties, "parties", 500), gatePct));
        }
        return new ItpPlanInput(projectId, wbs, workType, code, name, description, clean, input.RowVersion);
    }

    private async Task SaveItemsAsync(long planId, IReadOnlyList<ItpItemInput> items, bool isNew)
    {
        var existing = isNew ? [] : (await repo.ItemsAsync([planId])).ToDictionary(i => i.Id);
        foreach (var i in items.Where(i => i.Id is { } id && !existing.ContainsKey(id)))
            throw ValidationException.For("items", $"Bước kiểm {i.Id} không thuộc ITP này.");
        var keep = items.Where(i => i.Id is not null).Select(i => i.Id!.Value).ToHashSet();
        // removed steps first (their numbers can be reused), then renumbered ones in two passes (via 100000 + n) to avoid a transient duplicate
        foreach (var gone in existing.Keys.Where(id => !keep.Contains(id))) await repo.SoftDeleteItemAsync(gone, me.UserId);
        foreach (var i in items.Where(i => i.Id is not null)) await repo.UpdateItemAsync(i.Id!.Value, i with { SeqNo = i.SeqNo + 100000 }, me.UserId);
        foreach (var i in items.Where(i => i.Id is not null)) await repo.UpdateItemAsync(i.Id!.Value, i, me.UserId);
        foreach (var i in items.Where(i => i.Id is null)) await repo.InsertItemAsync(me.TenantId, planId, i, me.UserId);
    }

    public async Task<ItpPlanDto> CreateAsync(ItpPlanInput input)
    {
        await EnsureManageAsync(input.ProjectId);
        var clean = await CleanAsync(input, null);
        var id = await db.InTransactionAsync(async () =>
        {
            if (await repo.PlanCodeExistsAsync(Company(), clean.PlanCode, null)) throw new ConflictException($"Mã ITP {clean.PlanCode} đã có.", "ITP_CODE_EXISTS");
            var newId = await repo.InsertPlanAsync(me.TenantId, Company(), clean, me.UserId);
            await SaveItemsAsync(newId, clean.Items!, isNew: true);
            await audit.WriteAsync("CREATE", ItpValues.PlanEntity, newId, null, clean);
            return newId;
        });
        return await DtoAsync((await repo.PlanAsync(me.TenantId, Company(), id))!);
    }

    public async Task<ItpPlanDto> UpdateAsync(long id, ItpPlanInput input)
    {
        var p = await PlanRowAsync(id);
        await EnsureManageAsync(p.ProjectId);
        if (p.Status == ItpValues.Active)
            throw new BusinessRuleException("ITP_ACTIVE", "ITP đang áp dụng – ngừng áp dụng trước khi sửa bước kiểm (chứng từ đã lập không bị ảnh hưởng).");
        var clean = await CleanAsync(input, p);
        var rv = RowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (await repo.PlanCodeExistsAsync(Company(), clean.PlanCode, id)) throw new ConflictException($"Mã ITP {clean.PlanCode} đã có.", "ITP_CODE_EXISTS");
            if (!await repo.UpdatePlanAsync(id, clean, rv, me.UserId)) throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await SaveItemsAsync(id, clean.Items!, isNew: false);
            await audit.WriteAsync("UPDATE", ItpValues.PlanEntity, id, p, clean);
        });
        return await DtoAsync(await PlanRowAsync(id));
    }

    /// <summary>DRAFT / INACTIVE → ACTIVE (ghi thời điểm áp dụng); ACTIVE → INACTIVE.</summary>
    public async Task<ItpPlanDto> SetStatusAsync(long id, bool activate, ItpStatusInput input)
    {
        var p = await PlanRowAsync(id);
        await EnsureManageAsync(p.ProjectId);
        var to = activate ? ItpValues.Active : ItpValues.Inactive;
        if (activate ? p.Status == ItpValues.Active : p.Status != ItpValues.Active)
            throw new BusinessRuleException("INVALID_STATUS", activate ? "ITP đang áp dụng." : "ITP chưa được áp dụng.");
        if (activate && (await repo.ItemsAsync([id])).Count == 0) throw new BusinessRuleException("ITP_EMPTY", "ITP chưa có bước kiểm.");
        if (activate && p.WbsItemId is { } w && p.ProjectId is { } pid && await projects.WbsItemAsync(pid, w) is not { Status: "ACTIVE" })
            throw new BusinessRuleException("ITP_WBS_INACTIVE", "Hạng mục WBS của ITP đang ngừng sử dụng.");
        var rv = RowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetPlanStatusAsync(id, p.Status, to, rv, me.UserId)) throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await audit.WriteAsync(activate ? "ACTIVATE" : "DEACTIVATE", ItpValues.PlanEntity, id, new { p.Status }, new { Status = to });
        });
        return await DtoAsync(await PlanRowAsync(id));
    }

    /// <summary>Chỉ xóa ITP chưa từng áp dụng (DRAFT); ITP đã áp dụng được ngừng áp dụng để giữ lịch sử.</summary>
    public async Task DeleteAsync(long id, string? rowVersion)
    {
        var p = await PlanRowAsync(id);
        await EnsureManageAsync(p.ProjectId);
        if (p.Status != ItpValues.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ xóa ITP nháp – ITP đã áp dụng thì ngừng áp dụng.");
        var rv = RowVersion(rowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.DeletePlanAsync(id, rv, me.UserId)) throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("DELETE", ItpValues.PlanEntity, id, p, null);
        });
    }

    private static byte[] RowVersion(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) throw ValidationException.For("rowVersion", "Thiếu phiên bản dữ liệu (rowVersion).");
        try { return Convert.FromBase64String(v); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "Phiên bản dữ liệu không hợp lệ."); }
    }

    // ------------------------------------------------------------------ NCR suggestion (never creates anything)
    public async Task<NcrSuggestion> NcrSuggestionAsync(long inspectionId)
    {
        await authz.EnsurePermissionAsync(Permissions.Project.View);
        var i = await repo.InspectionAsync(me.TenantId, Company(), inspectionId) ?? throw new NotFoundException("Phiếu kiểm tra", inspectionId);
        await authz.EnsureProjectAccessAsync(i.ProjectId, Permissions.Project.View);
        var open = await repo.OpenNcrNosAsync(i.Id);
        var step = i.StepName is null ? "" : $" – bước kiểm {i.PlanCode} “{i.StepName}” ({ItpValues.PointName(i.PointType ?? ItpValues.Review)})";
        var description = $"Không phù hợp phát hiện ở phiếu kiểm tra {i.InspectionNo}{step}{(i.WbsCode is null ? "" : $", WBS {i.WbsCode}")}: {i.Findings ?? "(chưa ghi nội dung)"}";
        if (description.Length > 4000) description = description[..4000];
        var severity = i.PointType == ItpValues.Hold ? "MAJOR" : "MINOR";
        var reason = i.Status != "DONE" || i.Result != "FAIL" ? "Chỉ gợi ý lập NCR cho phiếu kiểm tra đã hoàn tất với kết quả không đạt (FAIL)."
            : open.Count > 0 ? $"Phiếu đã có NCR đang mở: {string.Join(", ", open)}." : null;
        return new NcrSuggestion(reason is null, reason, i.Id, i.InspectionNo, i.ProjectId, i.WbsItemId, i.WbsCode, i.ItpItemId, i.StepName, i.PointType,
            description, severity, open);
    }

    // ------------------------------------------------------------------ company setting
    public async Task<ItpSettingsDto> SettingsAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Project.View);
        var (value, source) = await gate.EnforcementAsync(me.TenantId, Company());
        return new ItpSettingsDto(value, source, await authz.HasPermissionAsync(Permissions.Core.ConfigManage));
    }

    public async Task<ItpSettingsDto> SaveSettingsAsync(ItpSettingsInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.ConfigManage);
        var value = ItpValues.ParseEnforcement(input?.ItpEnforcement) ?? throw ValidationException.For("itpEnforcement", "Chỉ NONE, WARN hoặc BLOCK.");
        var companyId = Company();
        var (before, source) = await gate.EnforcementAsync(me.TenantId, companyId);
        await db.InTransactionAsync(async () =>
        {
            var id = await settings.UpsertSettingAsync(me.TenantId, companyId, ItpValues.SettingKey, value, me.UserId);
            await audit.WriteAsync("UPDATE", "core.Setting", id, new { Key = ItpValues.SettingKey, Value = before, Source = source },
                new { Key = ItpValues.SettingKey, Value = value, Source = "COMPANY" });
        });
        return await SettingsAsync();
    }
}
