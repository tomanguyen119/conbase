using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Rfqs;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Purchasing;

public static class PlanStatus
{
    public const string Draft = "DRAFT";
    /// <summary>Issued: every line has a buyer and a sourcing method, buyers have been notified.</summary>
    public const string Approved = "APPROVED";
    public const string Closed = "CLOSED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Draft, Approved, Closed, Cancelled];
    /// <summary>A request line can be in one active plan only.</summary>
    public static readonly string[] Active = [Draft, Approved];
}

public static class PlanMethod
{
    public const string Rfq = "RFQ";
    public const string Framework = "FRAMEWORK";
    public const string Direct = "DIRECT";
    public static readonly string[] All = [Rfq, Framework, Direct];
}

public sealed class PurchasePlanQuery : ListQuery
{
    public long? ProjectId { get; set; }
}

public sealed class MyTaskQuery : ListQuery
{
    /// <summary>true (default) = only lines that are not fully ordered yet.</summary>
    public bool OpenOnly { get; set; } = true;
}

public sealed record PurchasePlanListItem(long Id, string PlanNo, string? Title, long ProjectId, string ProjectCode, string ProjectName, DateOnly PeriodFrom, DateOnly PeriodTo,
    int Lines, int Buyers, int DoneLines, string Status, DateTime CreatedAt, string? CreatedByName);

/// <summary>
/// Progress is derived, never stored: DONE when the request line's approved ordered quantity covers the planned quantity, IN_PROGRESS when a quotation
/// request or a purchase order (draft included) already exists for the request line, otherwise NOT_STARTED.
/// </summary>
public sealed record PurchasePlanLineDto(long Id, int LineNo, long? PrLineId, long? PrId, string? PrNo, long MaterialId, string MaterialCode, string MaterialName,
    string? CategoryName, string UomCode, decimal Quantity, DateOnly? PlannedDate, long? BuyerUserId, string? BuyerName, string? Method, long? ContractId,
    string? ContractNo, string? Note, decimal ReservedQuantity, decimal OrderedQuantity, bool HasRfq, string Progress);

public sealed record PurchasePlanDetail(long Id, string PlanNo, string? Title, long ProjectId, string ProjectCode, string ProjectName, DateOnly PeriodFrom, DateOnly PeriodTo,
    string? Note, string Status, DateTime? IssuedAt, string? IssuedByName, string RowVersion, DateTime CreatedAt, long? CreatedBy, string? CreatedByName,
    IReadOnlyList<PurchasePlanLineDto> Lines);

public sealed record PurchasePlanCandidate(long PrLineId, long PrId, string PrNo, long MaterialId, string MaterialCode, string MaterialName, long? CategoryId,
    string? CategoryName, string UomCode, decimal RemainingQuantity, DateOnly? RequiredDate, long? SuggestedBuyerUserId, string? SuggestedBuyerName);

public sealed record MyPurchaseTask(long PlanLineId, long PlanId, string PlanNo, long ProjectId, string ProjectCode, string ProjectName, long? PrId, string? PrNo,
    long MaterialId, string MaterialCode, string MaterialName, string UomCode, decimal Quantity, decimal ReservedQuantity, decimal OrderedQuantity,
    DateOnly? PlannedDate, string? Method, long? ContractId, string? ContractNo, string? Note, bool HasRfq, string Progress, bool IsOverdue);

public sealed record BuyerRuleDto(long Id, long CategoryId, string CategoryCode, string CategoryName, long BuyerUserId, string BuyerName);
public sealed record BuyerRuleInput(long CategoryId, long BuyerUserId);
/// <summary>Minimal internal-user option for buyer assignment (no contact details).</summary>
public sealed record BuyerOption(long Id, string FullName, string Username);

public sealed record PurchasePlanLineInput(long PrLineId, long? BuyerUserId, string? Method, long? ContractId, DateOnly? PlannedDate, string? Note);
public sealed record PurchasePlanInput(long ProjectId, string? Title, DateOnly? PeriodFrom, DateOnly? PeriodTo, string? Note, IReadOnlyList<PurchasePlanLineInput> Lines,
    string? RowVersion = null);
/// <summary>Re-assignment of one line of an issued plan (buyer away, method changed).</summary>
public sealed record PurchasePlanLineAssignInput(long? BuyerUserId, string? Method, long? ContractId, DateOnly? PlannedDate, string? Note);

// persistence rows
public sealed record PurchasePlanHeadRow(long Id, long TenantId, long CompanyId, string PlanNo, long ProjectId, string Status, long? CreatedBy);
public sealed record PurchasePlanLineRow(long Id, long? PrLineId, long? BuyerUserId, string? Method, long? ContractId, string MaterialName);
public sealed record PrLineForPlan(long Id, long PrId, string PrNo, long ProjectId, string PrStatus, long MaterialId, long UomId, decimal Quantity, decimal Reserved,
    long? BoqItemId, bool PlannedElsewhere);
public sealed record CleanPlanLine(long PrLineId, long MaterialId, long UomId, decimal Quantity, long? BoqItemId, long? BuyerUserId, string? Method, long? ContractId,
    DateOnly? PlannedDate, string? Note);

public interface IPurchasePlanRepository
{
    Task<PagedResult<PurchasePlanListItem>> ListAsync(long tenantId, long companyId, PurchasePlanQuery q, ProjectScope scope, long userId);
    Task<PurchasePlanHeadRow?> GetHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false);
    Task<PurchasePlanDetail?> GetAsync(long tenantId, long id);
    Task<IReadOnlyList<PurchasePlanLineRow>> LinesAsync(long planId);
    Task<IReadOnlyList<PurchasePlanCandidate>> CandidatesAsync(long tenantId, long companyId, long projectId, long? excludePlanId);
    Task<PrLineForPlan?> PrLineAsync(long tenantId, long companyId, long prLineId, long? excludePlanId);
    Task<bool> InternalUserAsync(long tenantId, long userId);
    Task<IReadOnlyList<BuyerOption>> BuyersAsync(long tenantId, string? search);
    /// <summary>Active framework contract of the company (any project), for FRAMEWORK lines.</summary>
    Task<bool> FrameworkUsableAsync(long tenantId, long companyId, long contractId);
    Task<long> InsertAsync(long tenantId, long companyId, string planNo, PurchasePlanInput i, DateOnly from, DateOnly to, long userId);
    Task<bool> UpdateAsync(long id, PurchasePlanInput i, DateOnly from, DateOnly to, byte[] rowVersion, long userId);
    Task ReplaceLinesAsync(long tenantId, long planId, IReadOnlyList<CleanPlanLine> lines, long userId);
    Task<bool> SetStatusAsync(long id, string from, string to, long userId, bool issued = false);
    Task<bool> AssignLineAsync(long planId, long lineId, PurchasePlanLineAssignInput i, long userId);
    Task<PagedResult<MyPurchaseTask>> MyTasksAsync(long tenantId, long companyId, long userId, MyTaskQuery q, DateOnly today);
    Task<IReadOnlyList<BuyerRuleDto>> RulesAsync(long tenantId, long companyId);
    Task<bool> CategoryExistsAsync(long tenantId, long categoryId);
    Task UpsertRuleAsync(long tenantId, long companyId, BuyerRuleInput i, long userId);
    Task<bool> DeleteRuleAsync(long companyId, long id);
}

/// <summary>
/// Purchase plan ("kế hoạch mua hàng"): after purchase requests are approved, the purchasing lead hands each request line to a buyer of the purchasing
/// department with a sourcing method – RFQ (ask quotations), FRAMEWORK (order at the prices of a framework contract) or DIRECT (direct order).
/// Issuing the plan notifies every buyer; the buyer then works from "my purchasing tasks". The plan never moves quantities or money: progress is
/// read from the quotation requests and purchase orders that reference the request lines.
/// </summary>
public sealed class PurchasePlanService(
    IPurchasePlanRepository repo, IPurchaseRequestRepository prs, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit,
    INumberingService numbering, INotificationService notifications, IClock clock)
{
    public async Task<PagedResult<PurchasePlanListItem>> ListAsync(PurchasePlanQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.OrderView);
        if (q.Status is not null && !PlanStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Purchase.OrderView);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<PurchasePlanDetail> GetAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Purchase.OrderView);
        return (await repo.GetAsync(me.TenantId, head.Id))!;
    }

    /// <summary>Approved request lines of the project with quantity still to source that are not in another active plan, with the suggested buyer.</summary>
    public async Task<IReadOnlyList<PurchasePlanCandidate>> CandidatesAsync(long projectId, long? excludePlanId)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.OrderManage);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Purchase.OrderManage);
        return await repo.CandidatesAsync(me.TenantId, me.CompanyId, projectId, excludePlanId);
    }

    public async Task<PurchasePlanDetail> CreateAsync(PurchasePlanInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.OrderManage);
        await authz.EnsureProjectAccessAsync(input.ProjectId, Permissions.Purchase.OrderManage);
        var id = await db.InTransactionAsync(async () =>
        {
            var (clean, from, to, lines) = await ValidateAsync(input, null);
            var no = await numbering.NextAsync("PURCHASE_PLAN", "KHM");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, no, clean, from, to, me.UserId);
            await repo.ReplaceLinesAsync(me.TenantId, newId, lines, me.UserId);
            await audit.WriteAsync("CREATE", "pur.PurchasePlan", newId, null, new { no, clean.ProjectId, clean.Title, from, to, lines });
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<PurchasePlanDetail> UpdateAsync(long id, PurchasePlanInput input)
    {
        var head = await HeadAsync(id, Permissions.Purchase.OrderManage);
        if (head.Status != PlanStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa kế hoạch ở trạng thái Nháp.");
        if (input.ProjectId != head.ProjectId) throw ValidationException.For("projectId", "Không đổi dự án của kế hoạch.");
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var (clean, from, to, lines) = await ValidateAsync(input, id);
            if (!await repo.UpdateAsync(id, clean, from, to, rv, me.UserId))
                throw new ConflictException("Kế hoạch đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceLinesAsync(me.TenantId, id, lines, me.UserId);
            await audit.WriteAsync("UPDATE", "pur.PurchasePlan", id, null, new { clean.Title, from, to, lines });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>DRAFT → APPROVED: every line needs a buyer and a method; each buyer is notified of the lines handed to them.</summary>
    public async Task<PurchasePlanDetail> IssueAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Purchase.OrderManage);
        if (head.Status != PlanStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ ban hành kế hoạch ở trạng thái Nháp.");
        await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.GetHeadAsync(me.TenantId, me.CompanyId, id, forUpdate: true))!;
            if (locked.Status != PlanStatus.Draft) throw new ConflictException("Kế hoạch vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            var lines = await repo.LinesAsync(id);
            if (lines.Count == 0) throw new BusinessRuleException("PLAN_NO_LINES", "Kế hoạch chưa có dòng vật tư.");
            var missing = lines.Where(l => l.BuyerUserId is null || l.Method is null).Select(l => l.MaterialName).ToList();
            if (missing.Count > 0)
                throw new BusinessRuleException("PLAN_NOT_ASSIGNED", $"Còn {missing.Count} dòng chưa phân công người mua hoặc hình thức mua (vd. {missing[0]}).");
            // the request lines may have been consumed by orders or other plans since the draft was saved
            foreach (var l in lines.Where(l => l.PrLineId is not null))
            {
                var pl = await repo.PrLineAsync(me.TenantId, me.CompanyId, l.PrLineId!.Value, id);
                if (pl is null || !PrStatus.Orderable.Contains(pl.PrStatus))
                    throw new BusinessRuleException("PR_NOT_APPROVED", $"Đề nghị của dòng '{l.MaterialName}' không còn ở trạng thái được mua.");
                if (pl.PlannedElsewhere) throw new ConflictException($"Dòng '{l.MaterialName}' đã nằm trong kế hoạch khác.", "PR_LINE_PLANNED");
            }
            if (!await repo.SetStatusAsync(id, PlanStatus.Draft, PlanStatus.Approved, me.UserId, issued: true))
                throw new ConflictException("Kế hoạch vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("ISSUE", "pur.PurchasePlan", id, new { head.Status }, new { Status = PlanStatus.Approved, buyers = lines.Select(l => l.BuyerUserId).Distinct() });
            foreach (var g in lines.GroupBy(l => l.BuyerUserId!.Value))
                await notifications.NotifyAsync(me.TenantId, [g.Key], "PURCHASE", $"Kế hoạch mua {head.PlanNo}: bạn được phân công {g.Count()} dòng vật tư",
                    string.Join(", ", g.Take(5).Select(l => l.MaterialName)) + (g.Count() > 5 ? "…" : ""), "pur.PurchasePlan", id);
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>Changes the buyer / method of one line. On an issued plan the new buyer is notified.</summary>
    public async Task<PurchasePlanDetail> AssignLineAsync(long id, long lineId, PurchasePlanLineAssignInput input)
    {
        var head = await HeadAsync(id, Permissions.Purchase.OrderManage);
        if (head.Status is not (PlanStatus.Draft or PlanStatus.Approved)) throw new BusinessRuleException("INVALID_STATUS", "Kế hoạch đã đóng hoặc đã hủy.");
        var line = (await repo.LinesAsync(id)).FirstOrDefault(l => l.Id == lineId) ?? throw new NotFoundException("Dòng kế hoạch", lineId);
        var clean = await ValidateAssignmentAsync(input.BuyerUserId, input.Method, input.ContractId, "", head.Status == PlanStatus.Approved);
        var note = AdminService.Optional(input.Note, "note", 500);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.AssignLineAsync(id, lineId, input with { BuyerUserId = clean.Buyer, Method = clean.Method, ContractId = clean.ContractId, Note = note }, me.UserId))
                throw new NotFoundException("Dòng kế hoạch", lineId);
            await audit.WriteAsync("ASSIGN_LINE", "pur.PurchasePlan", id, new { lineId, line.BuyerUserId, line.Method, line.ContractId },
                new { lineId, clean.Buyer, clean.Method, clean.ContractId, input.PlannedDate, note });
            if (head.Status == PlanStatus.Approved && clean.Buyer is { } buyer && buyer != line.BuyerUserId)
                await notifications.NotifyAsync(me.TenantId, [buyer], "PURCHASE", $"Kế hoạch mua {head.PlanNo}: bạn được phân công mua '{line.MaterialName}'", null,
                    "pur.PurchasePlan", id);
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<PurchasePlanDetail> CloseAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Purchase.OrderManage);
        if (head.Status != PlanStatus.Approved) throw new BusinessRuleException("INVALID_STATUS", "Chỉ đóng kế hoạch đã ban hành.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetStatusAsync(id, PlanStatus.Approved, PlanStatus.Closed, me.UserId))
                throw new ConflictException("Kế hoạch vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CLOSE", "pur.PurchasePlan", id, new { head.Status }, new { Status = PlanStatus.Closed });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>Cancels a draft or issued plan (with a reason): its request lines can be planned again. Orders already placed are not touched.</summary>
    public async Task<PurchasePlanDetail> CancelAsync(long id, ReasonInput input)
    {
        var head = await HeadAsync(id, Permissions.Purchase.OrderManage);
        var reason = AdminService.Required(input.Reason, "reason", 1000);
        if (head.Status is not (PlanStatus.Draft or PlanStatus.Approved)) throw new BusinessRuleException("INVALID_STATUS", "Kế hoạch đã đóng hoặc đã hủy.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetStatusAsync(id, head.Status, PlanStatus.Cancelled, me.UserId))
                throw new ConflictException("Kế hoạch vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CANCEL", "pur.PurchasePlan", id, new { head.Status }, new { Status = PlanStatus.Cancelled, reason });
            if (head.Status == PlanStatus.Approved)
            {
                var buyers = (await repo.LinesAsync(id)).Where(l => l.BuyerUserId is not null).Select(l => l.BuyerUserId!.Value).Distinct().ToList();
                await notifications.NotifyAsync(me.TenantId, buyers, "PURCHASE", $"Kế hoạch mua {head.PlanNo} đã hủy", reason, "pur.PurchasePlan", id);
            }
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>Lines of issued plans assigned to the caller – no extra permission beyond viewing orders: a buyer always sees their own work.</summary>
    public async Task<PagedResult<MyPurchaseTask>> MyTasksAsync(MyTaskQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.OrderView);
        return await repo.MyTasksAsync(me.TenantId, me.CompanyId, me.UserId, q, clock.Today);
    }

    // ------------------------------------------------------------ buyer rules
    /// <summary>Active internal users a purchasing manager may assign lines to (id and name only).</summary>
    public async Task<IReadOnlyList<BuyerOption>> BuyersAsync(string? search)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.OrderManage);
        return await repo.BuyersAsync(me.TenantId, string.IsNullOrWhiteSpace(search) ? null : search.Trim());
    }

    public async Task<IReadOnlyList<BuyerRuleDto>> RulesAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.OrderView);
        return await repo.RulesAsync(me.TenantId, me.CompanyId);
    }

    public async Task<IReadOnlyList<BuyerRuleDto>> SetRuleAsync(BuyerRuleInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.OrderManage);
        if (!await repo.CategoryExistsAsync(me.TenantId, input.CategoryId)) throw ValidationException.For("categoryId", "Nhóm vật tư không tồn tại.");
        if (!await repo.InternalUserAsync(me.TenantId, input.BuyerUserId)) throw ValidationException.For("buyerUserId", "Người mua phải là người dùng nội bộ đang hoạt động.");
        await db.InTransactionAsync(async () =>
        {
            await repo.UpsertRuleAsync(me.TenantId, me.CompanyId, input, me.UserId);
            await audit.WriteAsync("SET_BUYER_RULE", "pur.BuyerRule", input.CategoryId, null, input);
        });
        return await repo.RulesAsync(me.TenantId, me.CompanyId);
    }

    public async Task<IReadOnlyList<BuyerRuleDto>> DeleteRuleAsync(long ruleId)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.OrderManage);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.DeleteRuleAsync(me.CompanyId, ruleId)) throw new NotFoundException("Quy tắc phân công", ruleId);
            await audit.WriteAsync("DELETE_BUYER_RULE", "pur.BuyerRule", ruleId, null, null);
        });
        return await repo.RulesAsync(me.TenantId, me.CompanyId);
    }

    // ------------------------------------------------------------ helpers
    private async Task<PurchasePlanHeadRow> HeadAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var head = await repo.GetHeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Kế hoạch mua hàng", id);
        await authz.EnsureProjectAccessAsync(head.ProjectId, permission);
        return head;
    }

    private async Task<(long? Buyer, string? Method, long? ContractId)> ValidateAssignmentAsync(long? buyer, string? method, long? contractId, string prefix,
        bool required)
    {
        var f = (string name) => prefix.Length == 0 ? name : $"{prefix}.{name}";
        if (required && buyer is null) throw ValidationException.For(f("buyerUserId"), "Chọn người mua.");
        if (required && method is null) throw ValidationException.For(f("method"), "Chọn hình thức mua.");
        if (buyer is { } b && !await repo.InternalUserAsync(me.TenantId, b)) throw ValidationException.For(f("buyerUserId"), "Người mua phải là người dùng nội bộ đang hoạt động.");
        if (method is not null && !PlanMethod.All.Contains(method)) throw ValidationException.For(f("method"), "Hình thức mua không hợp lệ.");
        if (method == PlanMethod.Framework)
        {
            if (contractId is not { } c) throw ValidationException.For(f("contractId"), "Chọn hợp đồng nguyên tắc.");
            if (!await repo.FrameworkUsableAsync(me.TenantId, me.CompanyId, c)) throw ValidationException.For(f("contractId"), "Hợp đồng nguyên tắc không hiệu lực.");
        }
        else if (contractId is not null) throw ValidationException.For(f("contractId"), "Chỉ hình thức 'Theo hợp đồng nguyên tắc' mới chọn hợp đồng.");
        return (buyer, method, contractId);
    }

    /// <summary>Runs inside the write transaction: the purchase requests of the lines are locked so that two plans cannot take the same request line.</summary>
    private async Task<(PurchasePlanInput, DateOnly, DateOnly, IReadOnlyList<CleanPlanLine>)> ValidateAsync(PurchasePlanInput i, long? planId)
    {
        var title = AdminService.Optional(i.Title, "title", 255);
        var note = AdminService.Optional(i.Note, "note", 1000);
        if (i.Lines is null || i.Lines.Count == 0) throw ValidationException.For("lines", "Chọn ít nhất một dòng vật tư.");
        if (i.Lines.Count > 500) throw ValidationException.For("lines", "Tối đa 500 dòng.");
        if (i.Lines.Select(l => l.PrLineId).Distinct().Count() != i.Lines.Count) throw ValidationException.For("lines", "Mỗi dòng đề nghị chỉ xuất hiện một lần.");
        var locked = new HashSet<long>();
        var lines = new List<CleanPlanLine>();
        for (var n = 0; n < i.Lines.Count; n++)
        {
            var l = i.Lines[n];
            var pl = await repo.PrLineAsync(me.TenantId, me.CompanyId, l.PrLineId, planId) ?? throw ValidationException.For($"lines[{n}].prLineId", "Dòng đề nghị không tồn tại.");
            if (locked.Add(pl.PrId)) await prs.GetHeadAsync(me.TenantId, me.CompanyId, pl.PrId, forUpdate: true);
            if (pl.ProjectId != i.ProjectId) throw ValidationException.For($"lines[{n}].prLineId", "Đề nghị thuộc dự án khác.");
            if (!PrStatus.Orderable.Contains(pl.PrStatus)) throw new BusinessRuleException("PR_NOT_APPROVED", $"Đề nghị {pl.PrNo} chưa được duyệt hoặc đã đóng.");
            if (pl.PlannedElsewhere) throw new ConflictException($"Dòng {n + 1} ({pl.PrNo}) đã nằm trong kế hoạch mua khác.", "PR_LINE_PLANNED");
            var remaining = pl.Quantity - pl.Reserved;
            if (remaining <= 0) throw new BusinessRuleException("PR_LINE_SOURCED", $"Dòng {n + 1} ({pl.PrNo}) đã được đặt hàng đủ.");
            var (buyer, method, contractId) = await ValidateAssignmentAsync(l.BuyerUserId, l.Method, l.ContractId, $"lines[{n}]", required: false);
            lines.Add(new CleanPlanLine(pl.Id, pl.MaterialId, pl.UomId, remaining, pl.BoqItemId, buyer, method, contractId, l.PlannedDate,
                AdminService.Optional(l.Note, $"lines[{n}].note", 500)));
        }
        var from = i.PeriodFrom ?? clock.Today;
        var to = i.PeriodTo ?? lines.Select(l => l.PlannedDate).Where(d => d is not null).Select(d => d!.Value).DefaultIfEmpty(from.AddDays(30)).Max();
        if (to < from) throw ValidationException.For("periodTo", "Ngày kết thúc phải sau ngày bắt đầu.");
        return (i with { Title = title, Note = note }, from, to, lines);
    }
}
