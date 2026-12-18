using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Contracts;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Tenders;

public sealed record BidFloorRow(long Id, long TenantId, long TenderPackageId, string Kind, long? FloorId, decimal Amount, string Basis, long? ScenarioId,
    string? ScenarioName, string Status, long RequestedBy, string? RequestedByName, DateTime RequestedAt, long? DecidedBy, string? DecidedByName,
    DateTime? DecidedAt, string? DecisionNote, byte[] RowVersion);

public sealed record BidFloorDto(long Id, string Kind, long? FloorId, decimal Amount, string Basis, long? ScenarioId, string? ScenarioName, string Status,
    long RequestedBy, string? RequestedByName, DateTime RequestedAt, long? DecidedBy, string? DecidedByName, DateTime? DecidedAt, string? DecisionNote,
    string RowVersion);

/// <summary>Floor in force (if any), the request waiting for a decision, exceptions to the floor in force, everything else as history.</summary>
public sealed record BidFloorOverview(long TenderPackageId, BidFloorDto? Current, BidFloorDto? Pending, IReadOnlyList<BidFloorDto> Exceptions,
    IReadOnlyList<BidFloorDto> History, decimal? LowestAllowed, bool CanRequest, bool CanApprove, long UserId);

public sealed record BidFloorInput(decimal Amount, string? Basis, long? ScenarioId);
public sealed record BidFloorDecisionInput(string? Note, string? RowVersion);

/// <summary>The floor in force and the lowest approved exception to it (both VAT-inclusive, like a price revision's bid price).</summary>
public sealed record BidFloorCheck(decimal? Floor, decimal? LowestException);

public interface IBidFloorRepository
{
    Task<IReadOnlyList<BidFloorRow>> ListAsync(long tenantId, long packageId);
    Task<BidFloorRow?> GetAsync(long tenantId, long id);
    Task<long> InsertAsync(long tenantId, long companyId, long packageId, string kind, long? floorId, decimal amount, string basis, long? scenarioId, long userId);
    /// <summary>PENDING → APPROVED / REJECTED, only if the row version still matches.</summary>
    Task<bool> DecideAsync(long id, string status, long userId, string? note, byte[] rowVersion);
    /// <summary>A new floor is approved: the floor in force and its approved exceptions become SUPERSEDED, its pending exceptions CANCELLED.</summary>
    Task SupersedeAsync(long packageId);
    Task<bool> CancelAsync(long id, byte[] rowVersion);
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
/// Internal bid floor of a tender package (docs/19 §5.8, V079). A person with tnd.pricing.manage proposes the floor (or an exception: the lowest price
/// allowed under it) with its basis; another person with tnd.bidfloor.approve approves or rejects it – never the requester (also a CHECK in the database).
/// A price below the floor in force cannot be sent to price approval unless an approved exception covers it (checked in TenderService.SubmitPriceAsync,
/// which every price proposal goes through). Figures are VAT-inclusive.
/// </summary>
public sealed class BidFloorService(IBidFloorRepository repo, ITenderIntelRepository intel, TenderIntelAccess access, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit)
{
    private const decimal MaxAmount = 1_000_000_000_000_000m;

    private static BidFloorDto Dto(BidFloorRow r) => new(r.Id, r.Kind, r.FloorId, r.Amount, r.Basis, r.ScenarioId, r.ScenarioName, r.Status, r.RequestedBy,
        r.RequestedByName, r.RequestedAt, r.DecidedBy, r.DecidedByName, r.DecidedAt, r.DecisionNote, Convert.ToBase64String(r.RowVersion));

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
            rows.Where(r => !shown.Contains(r.Id)).Select(Dto).ToList(), lowest,
            await authz.HasPermissionAsync(Permissions.Tender.PricingManage), await authz.HasPermissionAsync(Permissions.Tender.BidFloorApprove), me.UserId);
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

    /// <summary>Proposes the floor of the package (replaces the floor in force once approved).</summary>
    public async Task<BidFloorOverview> RequestFloorAsync(long packageId, BidFloorInput input)
    {
        var p = await access.PackageAsync(packageId, Permissions.Tender.PricingManage);
        TenderIntelAccess.Open(p);
        var (amount, basis, scenarioId) = await CleanAsync(p, input);
        var rows = await repo.ListAsync(me.TenantId, p.Id);
        if (rows.Any(r => r.Kind == "FLOOR" && r.Status == "PENDING"))
            throw new ConflictException("Gói thầu đang có đề xuất giá sàn chờ duyệt – duyệt, từ chối hoặc hủy đề xuất đó trước.", "FLOOR_PENDING");
        await db.InTransactionAsync(async () =>
        {
            var id = await repo.InsertAsync(me.TenantId, me.CompanyId, p.Id, "FLOOR", null, amount, basis, scenarioId, me.UserId);
            await audit.WriteAsync("REQUEST_FLOOR", "tnd.BidFloor", id, null, new { packageId = p.Id, amount, basis, scenarioId });
        });
        return await OverviewAsync(p.Id);
    }

    /// <summary>Asks for an exception: the lowest price allowed under the floor in force, with the reason.</summary>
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
            await audit.WriteAsync("REQUEST_FLOOR_EXCEPTION", "tnd.BidFloor", id, null, new { packageId = p.Id, floorId = floor.Id, floorAmount = floor.Amount, amount, basis });
        });
        return await OverviewAsync(p.Id);
    }

    private async Task<(BidFloorRow Row, TiPackage Package)> PendingAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var row = await repo.GetAsync(me.TenantId, id) ?? throw new NotFoundException("Giá sàn", id);
        TiPackage p;
        try { p = await access.PackageAsync(row.TenderPackageId, permission); }
        catch (NotFoundException) { throw new NotFoundException("Giá sàn", id); }
        TenderIntelAccess.Open(p);
        if (row.Status != "PENDING") throw new BusinessRuleException("INVALID_STATUS", "Đề xuất này đã được xử lý.");
        return (row, p);
    }

    public async Task<BidFloorOverview> DecideAsync(long id, bool approve, BidFloorDecisionInput input)
    {
        var (row, p) = await PendingAsync(id, Permissions.Tender.BidFloorApprove);
        if (row.RequestedBy == me.UserId) throw new BusinessRuleException("SELF_APPROVAL", "Người đề xuất không tự duyệt giá sàn / ngoại lệ của mình.");
        var note = AdminService.Optional(input.Note, "note", 1000);
        if (!approve && note is null) throw ValidationException.For("note", "Nhập lý do từ chối.");
        var rv = ContractIntelAccess.Rv(input.RowVersion);
        if (approve && row.Kind == "EXCEPTION")
        {
            var current = (await repo.ListAsync(me.TenantId, p.Id)).FirstOrDefault(r => r.Kind == "FLOOR" && r.Status == "APPROVED");
            if (current is null || current.Id != row.FloorId)
                throw new BusinessRuleException("FLOOR_CHANGED", "Giá sàn đã thay đổi sau khi đề nghị ngoại lệ – đề nghị lại theo giá sàn mới.");
        }
        await db.InTransactionAsync(async () =>
        {
            if (approve && row.Kind == "FLOOR") await repo.SupersedeAsync(p.Id);
            if (!await repo.DecideAsync(id, approve ? "APPROVED" : "REJECTED", me.UserId, note, rv)) throw ContractIntelAccess.Stale("Giá sàn");
            await audit.WriteAsync(approve ? "APPROVE" : "REJECT", "tnd.BidFloor", id, new { row.Status, row.Kind, row.Amount },
                new { Status = approve ? "APPROVED" : "REJECTED", note });
        });
        return await OverviewAsync(p.Id);
    }

    /// <summary>The requester withdraws a request still waiting for a decision.</summary>
    public async Task<BidFloorOverview> CancelAsync(long id, BidFloorDecisionInput input)
    {
        var (row, p) = await PendingAsync(id, Permissions.Tender.PricingManage);
        if (row.RequestedBy != me.UserId) throw new ForbiddenException("Chỉ người đề xuất hủy được đề xuất của mình.");
        var rv = ContractIntelAccess.Rv(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.CancelAsync(id, rv)) throw ContractIntelAccess.Stale("Giá sàn");
            await audit.WriteAsync("CANCEL", "tnd.BidFloor", id, new { row.Status }, new { Status = "CANCELLED" });
        });
        return await OverviewAsync(p.Id);
    }
}
