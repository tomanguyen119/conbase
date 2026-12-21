using Conbase.Application.Abstractions;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

// ---- Cost settlement by WBS / phase / project (V067) ------------------------------------------------------------------------------------------------
// A settlement closes the cost of a WBS item and everything under it (a phase is a WBS node), or of the whole project, at a date. Once approved, the cost
// gate refuses new cost documents on that scope (WBS_SETTLED) and allocations cannot move cost into or out of it. A settled scope is reopened only through
// an approved reopen request (with a reason); the snapshot taken when the settlement was submitted stays as history. Nothing in the ledger is rewritten.

public static class CostSettlementStatus
{
    public const string Draft = "DRAFT";
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Approved = "APPROVED";
    public const string ReopenPending = "REOPEN_PENDING";
    public const string Reopened = "REOPENED";
    public const string Cancelled = "CANCELLED";
    /// <summary>Statuses that hold the scope: a second settlement of an overlapping scope is refused.</summary>
    public static readonly string[] Open = [Draft, PendingApproval, Approved, ReopenPending];
    /// <summary>Statuses in which the scope is closed to new cost.</summary>
    public static readonly string[] Closed = [Approved, ReopenPending];
}

public sealed record CostSettlementProject(long CompanyId, string ProjectCode, string ProjectName, string CurrencyCode, int Decimals);
public sealed record CostSettlementWbs(long Id, long? ParentId, string WbsCode, string WbsName, string Status);
public sealed record CostSettlementHead(long Id, long ProjectId, long? WbsItemId, string? WbsCode, string? WbsName, string SettlementNo, DateOnly AsOfDate,
    string Status, string? Note, decimal Budget, decimal Committed, decimal Incurred, decimal Settled, decimal EstimateAtCompletion, long? WorkflowInstanceId,
    DateTime? SubmittedAt, DateTime? ApprovedAt, string? ReopenReason, DateTime? ReopenRequestedAt, DateTime? ReopenedAt, DateTime CreatedAt,
    string? CreatedByName, string RowVersion);
public sealed record CostSettlementLineDto(long? WbsItemId, string? WbsCode, string? WbsName, long? CostCodeId, string? CostCode, string? CostName,
    decimal Budget, decimal Committed, decimal Incurred, decimal Settled, decimal EstimateToComplete, decimal EstimateAtCompletion, decimal Variance);
public sealed record CostSettlementWarning(string Code, string Severity, string Message);
/// <summary>
/// <c>Live</c>: the lines are worked out now from cost control (a draft); otherwise they are the snapshot frozen when the settlement was submitted.
/// <c>PostedAfterApproval</c>: cost recorded on the scope after approval – reversals (the gate stops every new cost since BAD-028), or entries posted
/// before that fix.
/// </summary>
public sealed record CostSettlementDetail(CostSettlementHead Head, string CurrencyCode, bool Live, IReadOnlyList<CostSettlementLineDto> Lines,
    decimal PostedAfterApproval, IReadOnlyList<CostSettlementWarning> Warnings);
public sealed record CostSettlementOverview(long ProjectId, string CurrencyCode, IReadOnlyList<CostSettlementHead> Items,
    IReadOnlyList<long> ClosedWbsItemIds, bool ProjectClosed);
/// <summary>One settled scope as the cost gate sees it: <c>CoveredWbsItemId</c> is the scope WBS item or one under it; null with a null scope = project.</summary>
public sealed record SettledScope(long SettlementId, string SettlementNo, long? ScopeWbsItemId, string? ScopeWbsCode, long? CoveredWbsItemId);

public sealed record CostSettlementInput(long? WbsItemId, DateOnly AsOfDate, string? Note);
public sealed record CostSettlementUpdateInput(DateOnly AsOfDate, string? Note, string RowVersion);
public sealed record CostSettlementReopenInput(string Reason, string RowVersion);
public sealed record CostSettlementSubmitInput(string RowVersion);

public interface ICostSettlementRepository
{
    Task<CostSettlementProject?> ProjectAsync(long tenantId, long projectId);
    Task<IReadOnlyList<CostSettlementWbs>> WbsAsync(long tenantId, long projectId);
    Task<IReadOnlyList<CostSettlementHead>> HeadsAsync(long tenantId, long projectId);
    Task<CostSettlementHead?> HeadAsync(long tenantId, long id);
    Task<IReadOnlyList<CostSettlementLineDto>> LinesAsync(long settlementId);
    /// <summary>Open settlements of the project, read with an update range lock (call inside the transaction that adds one).</summary>
    Task<IReadOnlyList<(long Id, long? WbsItemId)>> OpenScopesForUpdateAsync(long projectId);
    Task<long> InsertAsync(long tenantId, long companyId, long projectId, long? wbsItemId, string settlementNo, DateOnly asOfDate, string? note, long userId);
    Task<bool> UpdateDraftAsync(long id, DateOnly asOfDate, string? note, byte[] rowVersion, long userId);
    /// <summary>Replaces the lines and totals and moves the settlement to <paramref name="status"/> with its workflow instance (rowversion checked).</summary>
    Task<bool> SubmitAsync(long tenantId, long id, byte[] rowVersion, IReadOnlyList<CostSettlementLineDto> lines, long workflowInstanceId, long userId);
    Task<bool> RequestReopenAsync(long id, byte[] rowVersion, string reason, long workflowInstanceId, long userId);
    /// <summary>Sets the status; APPROVED stamps ApprovedAt, REOPENED stamps ReopenedAt, back to APPROVED clears the reopen request.</summary>
    Task SetStatusAsync(long id, string status, long userId);
    Task<bool> CancelDraftAsync(long id, byte[] rowVersion, long userId);
    /// <summary>Cost (COMMITTED + INCURRED, after allocation) recorded on the WBS items (null = whole project) after <paramref name="since"/>.</summary>
    Task<decimal> PostedAfterAsync(long tenantId, long projectId, IReadOnlyCollection<long>? wbsItemIds, DateTime since);
}

public static class CostSettlementCalc
{
    /// <summary>The scope WBS item and every item under it.</summary>
    public static HashSet<long> Subtree(long rootId, IReadOnlyList<CostSettlementWbs> wbs)
    {
        var children = wbs.Where(w => w.ParentId is not null).ToLookup(w => w.ParentId!.Value, w => w.Id);
        var set = new HashSet<long> { rootId };
        var stack = new Stack<long>([rootId]);
        while (stack.Count > 0)
            foreach (var c in children[stack.Pop()])
                if (set.Add(c)) stack.Push(c);
        return set;
    }

    /// <summary>Whether two scopes overlap (null = project, which overlaps everything).</summary>
    public static bool Overlaps(long? a, long? b, IReadOnlyList<CostSettlementWbs> wbs) =>
        a is null || b is null || Subtree(a.Value, wbs).Contains(b.Value) || Subtree(b.Value, wbs).Contains(a.Value);

    /// <summary>The cost control rows of the scope (all rows, including the cost not on a WBS item, for a project settlement).</summary>
    public static List<CostSettlementLineDto> Lines(IReadOnlyList<CostControlRow> rows, long? scopeWbsItemId, IReadOnlyList<CostSettlementWbs> wbs)
    {
        var scope = scopeWbsItemId is { } root ? Subtree(root, wbs) : null;
        return rows.Where(r => scope is null || (r.WbsItemId is { } w && scope.Contains(w)))
            .Where(r => r.Budget != 0 || r.Committed != 0 || r.Incurred != 0 || r.Settled != 0 || r.EstimateToComplete != 0)
            .Select(r => new CostSettlementLineDto(r.WbsItemId, r.WbsCode, r.WbsName, r.CostCodeId, r.CostCode, r.CostName, r.Budget, r.Committed, r.Incurred,
                r.Settled, r.EstimateToComplete, r.EstimateAtCompletion, r.Variance)).ToList();
    }

    /// <summary>What to look at before settling: commitments not yet incurred, cost still to come (ETC), cost without WBS, over-budget lines.</summary>
    public static List<CostSettlementWarning> Warnings(IReadOnlyList<CostSettlementLineDto> lines, bool projectScope, decimal postedAfter)
    {
        var w = new List<CostSettlementWarning>();
        var open = lines.Sum(l => Math.Max(0, l.Committed - l.Incurred));
        if (open > 0)
            w.Add(new("OPEN_COMMITMENT", "WARN", $"Còn {open:N0} đã cam kết nhưng chưa thực hiện (đơn hàng / hợp đồng chưa nghiệm thu hết) – đóng hoặc nghiệm thu trước khi quyết toán."));
        var etc = lines.Sum(l => l.EstimateToComplete);
        if (etc > 0)
            w.Add(new("COST_TO_COME", "WARN", $"Dự báo còn {etc:N0} chi phí chưa thực hiện (ETC) – xác nhận hạng mục đã hoàn thành."));
        var unpaid = lines.Sum(l => Math.Max(0, l.Incurred - l.Settled));
        if (unpaid > 0)
            w.Add(new("UNPAID", "INFO", $"Còn {unpaid:N0} chi phí đã thực hiện chưa thanh toán – quyết toán không chặn việc thanh toán."));
        if (projectScope && lines.Where(l => l.WbsItemId is null).Sum(l => l.Incurred + l.Committed) is var noWbs and > 0)
            w.Add(new("NO_WBS", "WARN", $"Có {noWbs:N0} chi phí chưa phân bổ WBS trong dự án."));
        var over = lines.Count(l => l.Variance < 0);
        if (over > 0) w.Add(new("OVER_BUDGET", "INFO", $"{over} dòng có chi phí hoàn thành (EAC) vượt ngân sách."));
        if (postedAfter != 0)
            w.Add(new("POSTED_AFTER", "WARN", $"Có {postedAfter:N0} chi phí ghi nhận vào phạm vi sau khi duyệt quyết toán (điều chỉnh giảm, hoặc chứng từ ghi trước khi khóa quyết toán áp dụng cho mọi nguồn) – xem lại hoặc mở lại quyết toán."));
        return w;
    }
}

/// <summary>
/// Cost settlement of a project (fin.report.view to read; fin.budget.manage to prepare, submit, cancel a draft and ask to reopen; approval through the
/// COST_SETTLEMENT workflow). Always inside the project scope of the user.
/// </summary>
public sealed class CostSettlementService(ICostSettlementRepository repo, ICostControlRepository costControl, ICurrentUser me, IAuthorizationService authz,
    IDbSession db, IAuditService audit, WorkflowService workflow, INumberingService numbering, IClock clock)
{
    private async Task<CostSettlementProject> ProjectAsync(long projectId, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        await authz.EnsureProjectAccessAsync(projectId, permission);
        var p = await repo.ProjectAsync(me.TenantId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        if (p.CompanyId != me.CompanyId) throw new NotFoundException("Dự án", projectId);
        return p;
    }

    private async Task<(CostSettlementHead H, CostSettlementProject P)> SettlementAsync(long id, string permission)
    {
        var h = await repo.HeadAsync(me.TenantId, id) ?? throw new NotFoundException("Quyết toán chi phí", id);
        return (h, await ProjectAsync(h.ProjectId, permission));
    }

    private static byte[] Rv(string? rowVersion)
    {
        if (string.IsNullOrEmpty(rowVersion)) throw ValidationException.For("rowVersion", "Thiếu phiên bản dữ liệu.");
        try { return Convert.FromBase64String(rowVersion); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "Phiên bản dữ liệu không hợp lệ."); }
    }

    private static ConflictException Changed() => new("Quyết toán vừa được người khác thay đổi. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");

    private static string? Clean(string? s, int max, string field, string label)
    {
        var v = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        if (v is not null && v.Length > max) throw ValidationException.For(field, $"{label} tối đa {max} ký tự.");
        return v;
    }

    private void CheckDate(DateOnly asOfDate)
    {
        if (asOfDate > clock.Today) throw ValidationException.For("asOfDate", "Ngày chốt quyết toán không được sau hôm nay.");
        if (asOfDate.Year < 2000) throw ValidationException.For("asOfDate", "Ngày chốt quyết toán không hợp lệ.");
    }

    public async Task<CostSettlementOverview> OverviewAsync(long projectId)
    {
        var p = await ProjectAsync(projectId, Permissions.Finance.ReportView);
        var heads = await repo.HeadsAsync(me.TenantId, projectId);
        var wbs = await repo.WbsAsync(me.TenantId, projectId);
        var closed = heads.Where(h => CostSettlementStatus.Closed.Contains(h.Status)).ToList();
        var ids = closed.Where(h => h.WbsItemId is not null).SelectMany(h => CostSettlementCalc.Subtree(h.WbsItemId!.Value, wbs)).Distinct().Order().ToList();
        return new CostSettlementOverview(projectId, p.CurrencyCode, heads, ids, closed.Any(h => h.WbsItemId is null));
    }

    public async Task<CostSettlementDetail> GetAsync(long id)
    {
        var (h, p) = await SettlementAsync(id, Permissions.Finance.ReportView);
        return await DetailAsync(h, p);
    }

    private async Task<List<CostSettlementLineDto>> LiveLinesAsync(long projectId, long? wbsItemId, IReadOnlyList<CostSettlementWbs> wbs)
    {
        var data = await costControl.DataAsync(me.TenantId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        return CostSettlementCalc.Lines(CostControlCalc.Build(projectId, data).Rows, wbsItemId, wbs);
    }

    private async Task<CostSettlementDetail> DetailAsync(CostSettlementHead h, CostSettlementProject p)
    {
        var wbs = await repo.WbsAsync(me.TenantId, h.ProjectId);
        var live = h.Status == CostSettlementStatus.Draft;
        var lines = live ? await LiveLinesAsync(h.ProjectId, h.WbsItemId, wbs) : (await repo.LinesAsync(h.Id)).ToList();
        decimal after = 0;
        if (h.ApprovedAt is { } at && CostSettlementStatus.Closed.Contains(h.Status))
            after = await repo.PostedAfterAsync(me.TenantId, h.ProjectId, h.WbsItemId is { } root ? CostSettlementCalc.Subtree(root, wbs) : null, at);
        return new CostSettlementDetail(h, p.CurrencyCode, live, lines, after, CostSettlementCalc.Warnings(lines, h.WbsItemId is null, after));
    }

    /// <summary>Opens a draft settlement of a WBS item (and what is under it) or of the project; refused when an open settlement covers an overlapping scope.</summary>
    public async Task<CostSettlementDetail> CreateAsync(long projectId, CostSettlementInput input)
    {
        var p = await ProjectAsync(projectId, Permissions.Finance.BudgetManage);
        CheckDate(input.AsOfDate);
        var note = Clean(input.Note, 1000, "note", "Ghi chú");
        var wbs = await repo.WbsAsync(me.TenantId, projectId);
        if (input.WbsItemId is { } wid && wbs.All(w => w.Id != wid))
            throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án.");
        long id = 0;
        await db.InTransactionAsync(async () =>
        {
            foreach (var (_, scope) in await repo.OpenScopesForUpdateAsync(projectId))
                if (CostSettlementCalc.Overlaps(scope, input.WbsItemId, wbs))
                    throw new BusinessRuleException("SETTLEMENT_OVERLAP", scope is null
                        ? "Dự án đang có quyết toán toàn dự án (nháp, chờ duyệt hoặc đã duyệt) – không lập thêm quyết toán chồng phạm vi."
                        : $"Hạng mục WBS {wbs.FirstOrDefault(w => w.Id == scope)?.WbsCode} đang có quyết toán chồng phạm vi (nháp, chờ duyệt hoặc đã duyệt).");
            var no = await numbering.NextAsync("COST_SETTLEMENT", "QTCP");
            id = await repo.InsertAsync(me.TenantId, p.CompanyId, projectId, input.WbsItemId, no, input.AsOfDate, note, me.UserId);
            await audit.WriteAsync("CREATE", "fin.CostSettlement", id, null, new { projectId, input.WbsItemId, no, input.AsOfDate, note });
        });
        return await GetAsync(id);
    }

    public async Task<CostSettlementDetail> UpdateAsync(long id, CostSettlementUpdateInput input)
    {
        var (h, _) = await SettlementAsync(id, Permissions.Finance.BudgetManage);
        if (h.Status != CostSettlementStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa quyết toán ở trạng thái Nháp.");
        CheckDate(input.AsOfDate);
        var note = Clean(input.Note, 1000, "note", "Ghi chú");
        var rv = Rv(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateDraftAsync(id, input.AsOfDate, note, rv, me.UserId)) throw Changed();
            await audit.WriteAsync("UPDATE", "fin.CostSettlement", id, new { h.AsOfDate, h.Note }, new { input.AsOfDate, note });
        });
        return await GetAsync(id);
    }

    /// <summary>Freezes the lines of the scope as they are now and sends the settlement for approval.</summary>
    public async Task<CostSettlementDetail> SubmitAsync(long id, CostSettlementSubmitInput input)
    {
        var (h, p) = await SettlementAsync(id, Permissions.Finance.BudgetManage);
        if (h.Status != CostSettlementStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ trình quyết toán ở trạng thái Nháp.");
        var rv = Rv(input.RowVersion);
        var wbs = await repo.WbsAsync(me.TenantId, h.ProjectId);
        var lines = await LiveLinesAsync(h.ProjectId, h.WbsItemId, wbs);
        if (lines.Count == 0) throw new BusinessRuleException("SETTLEMENT_EMPTY", "Phạm vi quyết toán chưa có ngân sách hay chi phí nào.");
        var scope = h.WbsItemId is null ? $"dự án {p.ProjectCode}" : $"WBS {h.WbsCode}";
        await db.InTransactionAsync(async () =>
        {
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.CostSettlement, id, h.SettlementNo,
                $"Quyết toán chi phí {scope} đến {h.AsOfDate:dd/MM/yyyy}", lines.Sum(l => l.Incurred), h.ProjectId, null));
            if (!await repo.SubmitAsync(me.TenantId, id, rv, lines, instanceId, me.UserId)) throw Changed();
            await audit.WriteAsync("SUBMIT", "fin.CostSettlement", id, new { h.Status },
                new { Status = CostSettlementStatus.PendingApproval, instanceId, Lines = lines.Count, Incurred = lines.Sum(l => l.Incurred) });
        });
        return await GetAsync(id);
    }

    public async Task<CostSettlementDetail> CancelAsync(long id, CostSettlementSubmitInput input)
    {
        var (h, _) = await SettlementAsync(id, Permissions.Finance.BudgetManage);
        if (h.Status != CostSettlementStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ hủy quyết toán ở trạng thái Nháp.");
        var rv = Rv(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.CancelDraftAsync(id, rv, me.UserId)) throw Changed();
            await audit.WriteAsync("CANCEL", "fin.CostSettlement", id, new { h.Status }, new { Status = CostSettlementStatus.Cancelled });
        });
        return await GetAsync(id);
    }

    /// <summary>Asks to reopen an approved settlement (reason required); the scope stays closed until the request is approved.</summary>
    public async Task<CostSettlementDetail> RequestReopenAsync(long id, CostSettlementReopenInput input)
    {
        var (h, p) = await SettlementAsync(id, Permissions.Finance.BudgetManage);
        if (h.Status != CostSettlementStatus.Approved) throw new BusinessRuleException("INVALID_STATUS", "Chỉ mở lại quyết toán đã duyệt.");
        var reason = Clean(input.Reason, 1000, "reason", "Lý do") ?? throw ValidationException.For("reason", "Nhập lý do mở lại quyết toán.");
        var rv = Rv(input.RowVersion);
        var scope = h.WbsItemId is null ? $"dự án {p.ProjectCode}" : $"WBS {h.WbsCode}";
        await db.InTransactionAsync(async () =>
        {
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.CostSettlement, id, h.SettlementNo,
                $"Mở lại quyết toán chi phí {scope}: {reason}", h.Incurred, h.ProjectId, null));
            if (!await repo.RequestReopenAsync(id, rv, reason, instanceId, me.UserId)) throw Changed();
            await audit.WriteAsync("REQUEST_REOPEN", "fin.CostSettlement", id, new { h.Status }, new { Status = CostSettlementStatus.ReopenPending, reason, instanceId });
        });
        return await GetAsync(id);
    }
}

/// <summary>Approval of a settlement (→ APPROVED) and of a reopen request (→ REOPENED); a refusal puts the document back where it was.</summary>
public sealed class CostSettlementHandler(ICostSettlementRepository repo, IAuditService audit, ICurrentUser me, IAuthorizationService authz) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.CostSettlement;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var h = await repo.HeadAsync(me.TenantId, documentId);
        if (h is null) return false;
        try { await authz.EnsureProjectAccessAsync(h.ProjectId, Permissions.Finance.ReportView); return true; }
        catch (AppException) { return false; }
    }

    private async Task<CostSettlementHead> HeadAsync(InstanceRow instance) =>
        await repo.HeadAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Quyết toán chi phí", instance.DocumentId);

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var h = await HeadAsync(instance);
        var to = h.Status switch
        {
            CostSettlementStatus.PendingApproval => CostSettlementStatus.Approved,
            CostSettlementStatus.ReopenPending => CostSettlementStatus.Reopened,
            _ => throw new BusinessRuleException("INVALID_STATUS", "Quyết toán không ở trạng thái chờ duyệt."),
        };
        await SetAsync(h, to, "APPROVE", instance);
    }

    public async Task OnRejectedAsync(InstanceRow instance) => await BackAsync(await HeadAsync(instance), instance, "REJECT");
    public async Task OnReturnedAsync(InstanceRow instance) => await BackAsync(await HeadAsync(instance), instance, "RETURN");
    public async Task OnCancelledAsync(InstanceRow instance) => await BackAsync(await HeadAsync(instance), instance, "WITHDRAW");

    /// <summary>A refused / returned / withdrawn settlement goes back to draft; a refused reopen request leaves the settlement approved.</summary>
    private async Task BackAsync(CostSettlementHead h, InstanceRow instance, string action)
    {
        var to = h.Status switch
        {
            CostSettlementStatus.PendingApproval => CostSettlementStatus.Draft,
            CostSettlementStatus.ReopenPending => CostSettlementStatus.Approved,
            _ => throw new BusinessRuleException("INVALID_STATUS", "Quyết toán không ở trạng thái chờ duyệt."),
        };
        await SetAsync(h, to, action, instance);
    }

    private async Task SetAsync(CostSettlementHead h, string status, string action, InstanceRow instance)
    {
        await repo.SetStatusAsync(h.Id, status, me.UserId);
        await audit.WriteAsync("WORKFLOW_" + action, "fin.CostSettlement", h.Id, new { h.Status, h.ReopenReason },
            new { Status = status, WorkflowInstanceId = instance.Id });
    }
}
