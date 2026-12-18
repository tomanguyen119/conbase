using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Contracts;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Tenders;

public sealed record BidFloorRow(long Id, long TenantId, long TenderPackageId, string Kind, long? FloorId, decimal Amount, string Basis, long? ScenarioId,
    string? ScenarioName, string Status, long RequestedBy, string? RequestedByName, DateTime RequestedAt, long? DecidedBy, string? DecidedByName,
    DateTime? DecidedAt, string? DecisionNote, byte[] RowVersion, long? WorkflowInstanceId);

public sealed record BidFloorDto(long Id, string Kind, long? FloorId, decimal Amount, string Basis, long? ScenarioId, string? ScenarioName, string Status,
    long RequestedBy, string? RequestedByName, DateTime RequestedAt, long? DecidedBy, string? DecidedByName, DateTime? DecidedAt, string? DecisionNote,
    string RowVersion, long? WorkflowInstanceId);

/// <summary>Floor in force (if any), the request waiting for approval, exceptions to the floor in force, everything else as history. A pending request is
/// decided in its workflow (WorkflowInstanceId, document type BID_FLOOR).</summary>
public sealed record BidFloorOverview(long TenderPackageId, BidFloorDto? Current, BidFloorDto? Pending, IReadOnlyList<BidFloorDto> Exceptions,
    IReadOnlyList<BidFloorDto> History, decimal? LowestAllowed, bool CanRequest, long UserId);

public sealed record BidFloorInput(decimal Amount, string? Basis, long? ScenarioId);
public sealed record BidFloorDecisionInput(string? Note, string? RowVersion);

/// <summary>The floor in force and the lowest approved exception to it (both VAT-inclusive, like a price revision's bid price).</summary>
public sealed record BidFloorCheck(decimal? Floor, decimal? LowestException);

public interface IBidFloorRepository
{
    Task<IReadOnlyList<BidFloorRow>> ListAsync(long tenantId, long packageId);
    Task<BidFloorRow?> GetAsync(long tenantId, long id);
    Task<long> InsertAsync(long tenantId, long companyId, long packageId, string kind, long? floorId, decimal amount, string basis, long? scenarioId, long userId);
    Task SetInstanceAsync(long id, long instanceId);
    /// <summary>PENDING → APPROVED / REJECTED by the workflow <paramref name="instanceId"/> of the request; never by the requester.</summary>
    Task<bool> DecideAsync(long id, long instanceId, string status, long userId);
    /// <summary>Exceptions waiting for approval under the floor in force of the package.</summary>
    Task<IReadOnlyList<long>> PendingExceptionsAsync(long packageId);
    /// <summary>A new floor is approved: the floor in force and its approved exceptions become SUPERSEDED, its pending exceptions CANCELLED.</summary>
    Task SupersedeAsync(long packageId);
    Task<bool> CancelAsync(long id);
    Task<BidFloorCheck> CheckAsync(long tenantId, long packageId);
}

/// <summary>Whether a price is below the floor and, if so, whether an approved exception covers it. Pure.</summary>
public static class BidFloorRules
{
    public static (bool Below, bool Covered) Evaluate(decimal price, BidFloorCheck check) =>
        check.Floor is { } f && price < f
            ? (true, check.LowestException is { } e && price >= e)
            : (false, false);

    private static readonly System.Globalization.CultureInfo Vi = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>Money in messages shown to users: Vietnamese grouping (4.700.000.000), never the invariant 4,700,000,000.</summary>
    public static string Vnd(decimal v) => v.ToString("N0", Vi);

    public static string Message(decimal price, decimal floor) =>
        $"Giá {Vnd(price)} thấp hơn giá sàn nội bộ {Vnd(floor)} – cần ngoại lệ giá sàn được duyệt trước khi trình giá.";
}

/// <summary>
/// Internal bid floor of a tender package (docs/19 §5.8, V079/V081). A person with tnd.pricing.manage proposes the floor (or an exception: the lowest price
/// allowed under it) with its basis; the request goes through the BID_FLOOR approval workflow (steps configured in Quy trình phê duyệt) – never approved
/// by the requester (workflow rule and a CHECK in the database). A price below the floor in force cannot be sent to price approval unless an approved
/// exception covers it (checked in TenderService.SubmitPriceAsync, which every price proposal goes through). Figures are VAT-inclusive.
/// </summary>
public sealed class BidFloorService(IBidFloorRepository repo, ITenderIntelRepository intel, TenderIntelAccess access, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit, WorkflowService workflow)
{
    private const decimal MaxAmount = 1_000_000_000_000_000m;

    internal static BidFloorDto Dto(BidFloorRow r) => new(r.Id, r.Kind, r.FloorId, r.Amount, r.Basis, r.ScenarioId, r.ScenarioName, r.Status, r.RequestedBy,
        r.RequestedByName, r.RequestedAt, r.DecidedBy, r.DecidedByName, r.DecidedAt, r.DecisionNote, Convert.ToBase64String(r.RowVersion), r.WorkflowInstanceId);

    public async Task<BidFloorOverview> GetAsync(long packageId)
    {
        var p = await access.PackageAsync(packageId, Permissions.Tender.PricingView);
        return await OverviewAsync(p.Id);
    }

    private async Task<BidFloorOverview> OverviewAsync(long packageId)
    {
        var rows = await repo.ListAsync(me.TenantId, packageId);
        var current = rows.FirstOrDefault(r => r.Kind == "FLOOR" && r.Status == "APPROVED");
        var pending = rows.FirstOrDefault(r => r.Kind == "FLOOR" && r.Status == "PENDING");
        var exceptions = current is null ? [] : rows.Where(r => r.Kind == "EXCEPTION" && r.FloorId == current.Id && r.Status is "APPROVED" or "PENDING").ToList();
        var shown = new HashSet<long>(exceptions.Select(e => e.Id));
        if (current is not null) shown.Add(current.Id);
        if (pending is not null) shown.Add(pending.Id);
        var lowest = current is null ? (decimal?)null
            : exceptions.Where(e => e.Status == "APPROVED").Select(e => (decimal?)e.Amount).Min() ?? current.Amount;
        return new BidFloorOverview(packageId, current is null ? null : Dto(current), pending is null ? null : Dto(pending), exceptions.Select(Dto).ToList(),
            rows.Where(r => !shown.Contains(r.Id)).Select(Dto).ToList(), lowest, await authz.HasPermissionAsync(Permissions.Tender.PricingManage), me.UserId);
    }

    private async Task<(decimal Amount, string Basis, long? ScenarioId)> CleanAsync(TiPackage p, BidFloorInput input)
    {
        if (input.Amount <= 0 || input.Amount > MaxAmount) throw ValidationException.For("amount", "Giá phải lớn hơn 0.");
        if (decimal.Round(input.Amount, 0) != input.Amount) throw ValidationException.For("amount", "Giá làm tròn đến đồng.");
        var basis = AdminService.Required(input.Basis, "basis", 1000);
        if (input.ScenarioId is { } sid)
        {
            var s = await intel.ScenarioAsync(me.TenantId, sid);
            if (s is null || s.TenderPackageId != p.Id) throw ValidationException.For("scenarioId", "Kịch bản giá không thuộc gói thầu này.");
        }
        return (input.Amount, basis, input.ScenarioId);
    }

    private async Task SubmitAsync(TiPackage p, long id, string kind, decimal amount, string basis)
    {
        var what = kind == "FLOOR" ? "Giá sàn" : "Ngoại lệ giá sàn";
        var title = $"{what} gói thầu {p.PackageCode} – {p.PackageName}: {BidFloorRules.Vnd(amount)}";
        if (title.Length > 255) title = title[..255];
        var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.BidFloor, id, p.PackageCode, title, amount, p.ProjectId, null));
        await repo.SetInstanceAsync(id, instanceId);
        await audit.WriteAsync(kind == "FLOOR" ? "REQUEST_FLOOR" : "REQUEST_FLOOR_EXCEPTION", "tnd.BidFloor", id, null,
            new { packageId = p.Id, amount, basis, instanceId });
    }

    /// <summary>Proposes the floor of the package (replaces the floor in force once approved) and submits it for approval.</summary>
    public async Task<BidFloorOverview> RequestFloorAsync(long packageId, BidFloorInput input)
    {
        var p = await access.PackageAsync(packageId, Permissions.Tender.PricingManage);
        TenderIntelAccess.Open(p);
        var (amount, basis, scenarioId) = await CleanAsync(p, input);
        var rows = await repo.ListAsync(me.TenantId, p.Id);
        if (rows.Any(r => r.Kind == "FLOOR" && r.Status == "PENDING"))
            throw new ConflictException("Gói thầu đang có đề xuất giá sàn chờ duyệt – chờ quy trình phê duyệt xong hoặc rút đề xuất đó trước.", "FLOOR_PENDING");
        await db.InTransactionAsync(async () =>
        {
            var id = await repo.InsertAsync(me.TenantId, me.CompanyId, p.Id, "FLOOR", null, amount, basis, scenarioId, me.UserId);
            await SubmitAsync(p, id, "FLOOR", amount, basis);
        });
        return await OverviewAsync(p.Id);
    }

    /// <summary>Asks for an exception (the lowest price allowed under the floor in force, with the reason) and submits it for approval.</summary>
    public async Task<BidFloorOverview> RequestExceptionAsync(long packageId, BidFloorInput input)
    {
        var p = await access.PackageAsync(packageId, Permissions.Tender.PricingManage);
        TenderIntelAccess.Open(p);
        var (amount, basis, scenarioId) = await CleanAsync(p, input);
        var rows = await repo.ListAsync(me.TenantId, p.Id);
        var floor = rows.FirstOrDefault(r => r.Kind == "FLOOR" && r.Status == "APPROVED")
            ?? throw new BusinessRuleException("NO_FLOOR", "Gói thầu chưa có giá sàn được duyệt – không cần ngoại lệ.");
        if (amount >= floor.Amount) throw ValidationException.For("amount", $"Giá ngoại lệ phải thấp hơn giá sàn {BidFloorRules.Vnd(floor.Amount)}.");
        if (rows.Any(r => r.Kind == "EXCEPTION" && r.FloorId == floor.Id && r.Status == "PENDING"))
            throw new ConflictException("Đã có đề nghị ngoại lệ chờ duyệt cho giá sàn này.", "EXCEPTION_PENDING");
        await db.InTransactionAsync(async () =>
        {
            var id = await repo.InsertAsync(me.TenantId, me.CompanyId, p.Id, "EXCEPTION", floor.Id, amount, basis, scenarioId, me.UserId);
            await SubmitAsync(p, id, "EXCEPTION", amount, basis);
        });
        return await OverviewAsync(p.Id);
    }

    /// <summary>The requester withdraws a request still waiting for approval (its workflow request is cancelled with it).</summary>
    public async Task<BidFloorOverview> CancelAsync(long id, BidFloorDecisionInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Tender.PricingManage);
        var row = await repo.GetAsync(me.TenantId, id) ?? throw new NotFoundException("Giá sàn", id);
        TiPackage p;
        try { p = await access.PackageAsync(row.TenderPackageId, Permissions.Tender.PricingManage); }
        catch (NotFoundException) { throw new NotFoundException("Giá sàn", id); }
        TenderIntelAccess.Open(p);
        if (row.Status != "PENDING") throw new BusinessRuleException("INVALID_STATUS", "Đề xuất này đã được xử lý.");
        if (row.RequestedBy != me.UserId) throw new ForbiddenException("Chỉ người đề xuất hủy được đề xuất của mình.");
        var note = AdminService.Optional(input.Note, "note", 1000);
        if (row.WorkflowInstanceId is { } instanceId) await workflow.CancelAsync(instanceId, note); // the handler sets CANCELLED
        else
            await db.InTransactionAsync(async () =>
            {
                if (!await repo.CancelAsync(id)) throw ContractIntelAccess.Stale("Giá sàn");
                await audit.WriteAsync("CANCEL", "tnd.BidFloor", id, new { row.Status }, new { Status = "CANCELLED" });
            });
        return await OverviewAsync(p.Id);
    }
}

/// <summary>
/// Workflow callbacks of BID_FLOOR. Approved: a floor replaces the floor in force (its approved exceptions are superseded, pending ones cancelled with
/// their requests); an exception is approved only if the floor it was asked under is still in force. Rejected or returned: REJECTED (the requester asks
/// again). Cancelled: CANCELLED.
/// </summary>
public sealed class BidFloorHandler(IBidFloorRepository repo, TenderIntelAccess access, ICurrentUser me, IAuditService audit, WorkflowObsoleteCanceller obsolete)
    : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.BidFloor;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var row = await repo.GetAsync(me.TenantId, documentId);
        if (row is null) return false;
        try { await access.PackageAsync(row.TenderPackageId, Permissions.Tender.PricingView); return true; }
        catch (AppException) { return false; }
    }

    private async Task<BidFloorRow> PendingAsync(InstanceRow instance)
    {
        var row = await repo.GetAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Giá sàn", instance.DocumentId);
        if (row.Status != "PENDING" || row.WorkflowInstanceId != instance.Id)
            throw new BusinessRuleException("INVALID_STATUS", "Đề xuất giá sàn không ở trạng thái chờ duyệt của quy trình này.");
        return row;
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var row = await PendingAsync(instance);
        var current = (await repo.ListAsync(me.TenantId, row.TenderPackageId)).FirstOrDefault(r => r.Kind == "FLOOR" && r.Status == "APPROVED");
        if (row.Kind == "EXCEPTION" && (current is null || current.Id != row.FloorId))
            throw new BusinessRuleException("FLOOR_CHANGED", "Giá sàn đã thay đổi sau khi đề nghị ngoại lệ – hãy từ chối; người đề xuất đề nghị lại theo giá sàn mới.");
        if (row.Kind == "FLOOR")
        {
            foreach (var e in await repo.PendingExceptionsAsync(row.TenderPackageId))
                await obsolete.CancelAsync(DocumentTypes.BidFloor, e, "Giá sàn mới đã được duyệt – đề nghị ngoại lệ theo giá sàn cũ không còn hiệu lực.");
            await repo.SupersedeAsync(row.TenderPackageId);
        }
        if (!await repo.DecideAsync(row.Id, instance.Id, "APPROVED", me.UserId)) throw ContractIntelAccess.Stale("Giá sàn");
        await audit.WriteAsync("APPROVE", "tnd.BidFloor", row.Id, new { row.Status, row.Kind, row.Amount }, new { Status = "APPROVED", WorkflowInstanceId = instance.Id });
    }

    public Task OnRejectedAsync(InstanceRow instance) => RejectAsync(instance, "WORKFLOW_REJECTED");
    public Task OnReturnedAsync(InstanceRow instance) => RejectAsync(instance, "WORKFLOW_RETURNED");

    private async Task RejectAsync(InstanceRow instance, string action)
    {
        var row = await PendingAsync(instance);
        if (!await repo.DecideAsync(row.Id, instance.Id, "REJECTED", me.UserId)) throw ContractIntelAccess.Stale("Giá sàn");
        await audit.WriteAsync(action, "tnd.BidFloor", row.Id, new { row.Status }, new { Status = "REJECTED", WorkflowInstanceId = instance.Id });
    }

    public async Task OnCancelledAsync(InstanceRow instance)
    {
        var row = await PendingAsync(instance);
        if (!await repo.CancelAsync(row.Id)) throw ContractIntelAccess.Stale("Giá sàn");
        await audit.WriteAsync("CANCEL", "tnd.BidFloor", row.Id, new { row.Status }, new { Status = "CANCELLED", WorkflowInstanceId = instance.Id });
    }
}
