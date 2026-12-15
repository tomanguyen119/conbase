using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Rfqs;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Contracts;

public static class AppendixStatus
{
    public const string Draft = "DRAFT";
    public const string Pending = "PENDING_APPROVAL";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Cancelled = "CANCELLED";
    public const string PriceAdjustment = "PRICE_ADJUSTMENT";
}

public sealed record PriceAppendixItemDto(long Id, int LineNo, long MaterialId, string MaterialCode, string MaterialName, string UomCode, decimal? OldUnitPrice,
    decimal? OldVatRate, decimal UnitPrice, decimal VatRate, decimal? MaxQuantity, decimal OrderedQuantity, string? Note);
public sealed record PriceAppendixDetail(long Id, long ContractId, string ContractNo, string ContractName, long ProjectId, string ProjectCode, long PartnerId,
    string PartnerName, string CurrencyCode, string AppendixNo, DateOnly? SignedDate, DateOnly? EffectiveDate, DateOnly? NewExpiryDate, decimal? NewCeiling,
    DateOnly? ContractExpiryDate, decimal? ContractCeiling, string? Description, string Status, long? WorkflowInstanceId, DateTime? ApprovedAt,
    string? CancelReason, string RowVersion, DateTime CreatedAt, long? CreatedBy, string? CreatedByName)
{
    public IReadOnlyList<PriceAppendixItemDto> Items { get; init; } = [];
}

public sealed record PriceAppendixItemInput(long MaterialId, decimal UnitPrice, decimal VatRate, decimal? MaxQuantity, string? Note);
public sealed record PriceAppendixInput(DateOnly? SignedDate, DateOnly? EffectiveDate, DateOnly? NewExpiryDate, decimal? NewCeiling, string? Description,
    IReadOnlyList<PriceAppendixItemInput>? Items, string? RowVersion = null);

/// <summary>Price of a material in force on a date (ctr.fn_FrameworkPrices) with the quantity already ordered against the contract.</summary>
public sealed record FrameworkPriceRef(long MaterialId, long UomId, decimal UnitPrice, decimal VatRate, decimal? MaxQuantity, decimal Ordered);
public sealed record AppendixHeadRow(long Id, long TenantId, long ContractId, string AppendixNo, string AppendixType, DateOnly? EffectiveDate,
    DateOnly? NewExpiryDate, decimal? NewCeiling, string Status, long? CreatedBy);
public sealed record FrameworkContractRow(long Id, long TenantId, long CompanyId, string ContractNo, long ProjectId, long PartnerId, string Status,
    bool IsFramework, DateOnly? EffectiveDate, DateOnly? ExpiryDate, decimal? FrameworkCeiling, decimal Ordered, long? CreatedBy);
public sealed record CleanAppendixItem(long MaterialId, long UomId, decimal? OldUnitPrice, decimal? OldVatRate, decimal UnitPrice, decimal VatRate,
    decimal? MaxQuantity, string? Note);

public interface IPriceAppendixRepository
{
    Task<FrameworkContractRow?> ContractAsync(long tenantId, long companyId, long contractId, bool forUpdate = false);
    Task<AppendixHeadRow?> HeadAsync(long tenantId, long id);
    Task<PriceAppendixDetail?> GetAsync(long tenantId, long id);
    Task<bool> HasOpenAsync(long contractId, long? excludeId);
    Task<IReadOnlyList<FrameworkPriceRef>> PricesAsync(long contractId, DateOnly onDate);
    Task<string> NextNoAsync(long contractId);
    Task<long> InsertAsync(long tenantId, long contractId, string no, PriceAppendixInput i, long userId);
    Task<bool> UpdateAsync(long id, PriceAppendixInput i, byte[] rowVersion, long userId);
    Task ReplaceItemsAsync(long tenantId, long appendixId, IReadOnlyList<CleanAppendixItem> items, long userId);
    Task<bool> SetStatusAsync(long id, string from, string to, long userId, string? reason = null);
    Task SetWorkflowAsync(long id, long instanceId, long userId);
    /// <summary>Approves the appendix and applies its expiry date / ceiling to the contract.</summary>
    Task ApplyAsync(AppendixHeadRow a, DateOnly today, long userId);
    Task<IReadOnlyList<long>> BuyerIdsAsync(long contractId);
}

/// <summary>
/// Price-adjustment appendix of a framework (price-list) supply contract ("phụ lục điều chỉnh giá"). The signed price list is never edited:
/// an approved appendix changes prices / VAT / maximum quantities, adds materials, extends the expiry date or changes the ceiling from its
/// EffectiveDate. Purchase orders take the price in force on their order date; orders already approved keep their prices.
/// Approval: workflow CONTRACT_APPENDIX.
/// </summary>
public sealed class PriceAppendixService(IPriceAppendixRepository repo, IContractRepository contracts, ICurrentUser me, IAuthorizationService authz,
    IDbSession db, IAuditService audit, WorkflowService workflow)
{
    private const string Entity = "ctr.Appendix";

    public async Task<PriceAppendixDetail> GetAsync(long id)
    {
        var a = await repo.HeadAsync(me.TenantId, id) ?? throw new NotFoundException("Phụ lục", id);
        await ContractAsync(a.ContractId, Permissions.Contract.View);
        if (a.AppendixType != AppendixStatus.PriceAdjustment) throw new NotFoundException("Phụ lục điều chỉnh giá", id);
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<PriceAppendixDetail> CreateAsync(long contractId, PriceAppendixInput input)
    {
        await ContractAsync(contractId, Permissions.Contract.Manage);
        var id = await db.InTransactionAsync(async () =>
        {
            var c = await LockAsync(contractId);
            if (await repo.HasOpenAsync(contractId, null))
                throw new BusinessRuleException("APPENDIX_OPEN", "Hợp đồng đang có phụ lục điều chỉnh giá chưa duyệt – hoàn tất hoặc hủy phụ lục đó trước.");
            var (clean, items) = await ValidateAsync(c, input);
            var no = await repo.NextNoAsync(contractId);
            var newId = await repo.InsertAsync(me.TenantId, contractId, no, clean, me.UserId);
            await repo.ReplaceItemsAsync(me.TenantId, newId, items, me.UserId);
            await audit.WriteAsync("CREATE", Entity, newId, null, new { no, c.ContractNo, clean.EffectiveDate, clean.NewExpiryDate, clean.NewCeiling, items });
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<PriceAppendixDetail> UpdateAsync(long id, PriceAppendixInput input)
    {
        var a = await DraftAsync(id);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var c = await LockAsync(a.ContractId);
            var (clean, items) = await ValidateAsync(c, input);
            if (!await repo.UpdateAsync(id, clean, rv, me.UserId))
                throw new ConflictException("Phụ lục đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceItemsAsync(me.TenantId, id, items, me.UserId);
            await audit.WriteAsync("UPDATE", Entity, id, null, new { clean.EffectiveDate, clean.NewExpiryDate, clean.NewCeiling, items });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<PriceAppendixDetail> SubmitAsync(long id)
    {
        var a = await DraftAsync(id);
        await db.InTransactionAsync(async () =>
        {
            var c = await LockAsync(a.ContractId);
            var d = (await repo.GetAsync(me.TenantId, id))!;
            // re-check against the current state (orders placed since the draft was saved)
            var (_, items) = await ValidateAsync(c, new PriceAppendixInput(d.SignedDate, d.EffectiveDate, d.NewExpiryDate, d.NewCeiling, d.Description,
                d.Items.Select(x => new PriceAppendixItemInput(x.MaterialId, x.UnitPrice, x.VatRate, x.MaxQuantity, x.Note)).ToList()));
            await repo.ReplaceItemsAsync(me.TenantId, id, items, me.UserId);
            if (!await repo.SetStatusAsync(id, AppendixStatus.Draft, AppendixStatus.Pending, me.UserId))
                throw new ConflictException("Phụ lục vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.ContractAppendix, id, a.AppendixNo,
                $"Phụ lục điều chỉnh giá {a.AppendixNo} – HĐ {c.ContractNo}", d.NewCeiling ?? 0, c.ProjectId, null));
            await repo.SetWorkflowAsync(id, instanceId, me.UserId);
            await audit.WriteAsync("SUBMIT", Entity, id, new { a.Status }, new { Status = AppendixStatus.Pending, instanceId });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<PriceAppendixDetail> CancelAsync(long id, ReasonInput input)
    {
        var a = await DraftAsync(id);
        var reason = AdminService.Required(input.Reason, "reason", 500);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetStatusAsync(id, AppendixStatus.Draft, AppendixStatus.Cancelled, me.UserId, reason))
                throw new ConflictException("Phụ lục vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CANCEL", Entity, id, new { a.Status }, new { Status = AppendixStatus.Cancelled, reason });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    // ---------------------------------------------------------------- helpers
    private async Task<FrameworkContractRow> ContractAsync(long contractId, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var c = await repo.ContractAsync(me.TenantId, me.CompanyId, contractId) ?? throw new NotFoundException("Hợp đồng", contractId);
        await authz.EnsureProjectAccessAsync(c.ProjectId, permission);
        return c;
    }

    private async Task<FrameworkContractRow> LockAsync(long contractId)
    {
        var c = (await repo.ContractAsync(me.TenantId, me.CompanyId, contractId, forUpdate: true))!;
        if (!c.IsFramework) throw new BusinessRuleException("NOT_FRAMEWORK", "Chỉ hợp đồng nguyên tắc có phụ lục điều chỉnh bảng giá. Hợp đồng khác điều chỉnh qua phát sinh.");
        if (c.Status != ContractStatus.Active) throw new BusinessRuleException("CONTRACT_NOT_ACTIVE", $"Hợp đồng {c.ContractNo} chưa hiệu lực hoặc đã kết thúc.");
        return c;
    }

    private async Task<AppendixHeadRow> DraftAsync(long id)
    {
        var a = await repo.HeadAsync(me.TenantId, id) ?? throw new NotFoundException("Phụ lục", id);
        await ContractAsync(a.ContractId, Permissions.Contract.Manage);
        if (a.AppendixType != AppendixStatus.PriceAdjustment) throw new NotFoundException("Phụ lục điều chỉnh giá", id);
        if (a.Status != AppendixStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa, trình hoặc hủy phụ lục ở trạng thái Nháp.");
        return a;
    }

    private async Task<(PriceAppendixInput, IReadOnlyList<CleanAppendixItem>)> ValidateAsync(FrameworkContractRow c, PriceAppendixInput i)
    {
        var effective = i.EffectiveDate ?? throw ValidationException.For("effectiveDate", "Nhập ngày áp dụng giá mới.");
        if (c.EffectiveDate is { } from && effective < from) throw ValidationException.For("effectiveDate", "Ngày áp dụng phải trong thời hạn hợp đồng.");
        if (i.NewExpiryDate is { } ne)
        {
            if (c.ExpiryDate is { } cur && ne <= cur) throw ValidationException.For("newExpiryDate", $"Ngày hết hạn mới phải sau ngày hết hạn hiện tại ({cur:dd/MM/yyyy}).");
            if (ne < effective) throw ValidationException.For("newExpiryDate", "Ngày hết hạn mới phải từ ngày áp dụng trở đi.");
        }
        var expiry = i.NewExpiryDate ?? c.ExpiryDate;
        if (expiry is { } to && effective > to) throw ValidationException.For("effectiveDate", "Ngày áp dụng phải trong thời hạn hợp đồng (gia hạn bằng ô ‘Ngày hết hạn mới’).");
        if (i.NewCeiling is { } ceiling)
        {
            if (ceiling <= 0) throw ValidationException.For("newCeiling", "Hạn mức phải > 0.");
            if (ceiling < c.Ordered) throw ValidationException.For("newCeiling", $"Hạn mức mới không được thấp hơn giá trị đã đặt hàng ({c.Ordered:N0}).");
            if (ceiling == c.FrameworkCeiling) throw ValidationException.For("newCeiling", "Hạn mức mới trùng hạn mức hiện tại.");
        }
        var input = i.Items ?? [];
        if (input.Count > 500) throw ValidationException.For("items", "Tối đa 500 dòng.");
        var current = (await repo.PricesAsync(c.Id, effective)).ToDictionary(x => x.MaterialId);
        var items = new List<CleanAppendixItem>();
        for (var n = 0; n < input.Count; n++)
        {
            var x = input[n];
            if (x.UnitPrice < 0) throw ValidationException.For($"items[{n}].unitPrice", "Đơn giá không được âm.");
            if (x.VatRate is < 0 or > 100) throw ValidationException.For($"items[{n}].vatRate", "Thuế suất từ 0 đến 100%.");
            if (x.MaxQuantity is <= 0) throw ValidationException.For($"items[{n}].maxQuantity", "Khối lượng tối đa phải > 0 (bỏ trống nếu không giới hạn).");
            var m = await contracts.MaterialAsync(me.TenantId, x.MaterialId) ?? throw ValidationException.For($"items[{n}].materialId", "Vật tư không tồn tại.");
            if (items.Any(y => y.MaterialId == m.Id)) throw ValidationException.For($"items[{n}].materialId", $"Vật tư '{m.Name}' bị lặp.");
            current.TryGetValue(m.Id, out var old);
            if (old is null && m.Status != MaterialStatus.Active) throw ValidationException.For($"items[{n}].materialId", $"Vật tư '{m.Name}' chưa được kích hoạt.");
            if (old is not null && x.MaxQuantity is { } max && max < old.Ordered)
                throw ValidationException.For($"items[{n}].maxQuantity", $"Khối lượng tối đa không được thấp hơn khối lượng đã đặt ({old.Ordered:0.###}).");
            if (old is not null && old.UnitPrice == x.UnitPrice && old.VatRate == x.VatRate && old.MaxQuantity == x.MaxQuantity)
                throw ValidationException.For($"items[{n}].unitPrice", $"Dòng '{m.Name}' không thay đổi gì so với giá đang áp dụng – bỏ dòng này.");
            items.Add(new CleanAppendixItem(m.Id, old?.UomId ?? m.BaseUomId, old?.UnitPrice, old?.VatRate, x.UnitPrice, x.VatRate, x.MaxQuantity,
                AdminService.Optional(x.Note, $"items[{n}].note", 500)));
        }
        if (items.Count == 0 && i.NewExpiryDate is null && i.NewCeiling is null)
            throw ValidationException.For("items", "Phụ lục phải thay đổi ít nhất một đơn giá, thời hạn hoặc hạn mức.");
        var clean = i with { Description = AdminService.Optional(i.Description, "description", 4000) };
        return (clean, items);
    }
}

/// <summary>CONTRACT_APPENDIX approval: the appendix takes effect (prices from its effective date, new expiry date and ceiling at once).</summary>
public sealed class PriceAppendixHandler(IPriceAppendixRepository repo, IAuditService audit, ICurrentUser me, IAuthorizationService authz,
    INotificationService notifications, IClock clock) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.ContractAppendix;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var a = await repo.HeadAsync(me.TenantId, documentId);
        if (a is null) return false;
        var c = await repo.ContractAsync(me.TenantId, me.CompanyId, a.ContractId);
        if (c is null) return false;
        try { await authz.EnsureProjectAccessAsync(c.ProjectId, Permissions.Contract.View); return true; }
        catch (AppException) { return false; }
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var a = await repo.HeadAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Phụ lục", instance.DocumentId);
        var c = await repo.ContractAsync(me.TenantId, me.CompanyId, a.ContractId, forUpdate: true) ?? throw new NotFoundException("Hợp đồng", a.ContractId);
        if (c.Status != ContractStatus.Active) throw new BusinessRuleException("CONTRACT_NOT_ACTIVE", $"Hợp đồng {c.ContractNo} không còn hiệu lực – không thể duyệt phụ lục.");
        if (a.NewCeiling is { } ceiling && ceiling < c.Ordered)
            throw new BusinessRuleException("CEILING_BELOW_ORDERED", $"Hạn mức mới thấp hơn giá trị đã đặt hàng ({c.Ordered:N0}).");
        await repo.ApplyAsync(a, clock.Today, me.UserId);
        await audit.WriteAsync("APPROVE", "ctr.Appendix", a.Id, new { a.Status },
            new { Status = AppendixStatus.Approved, a.EffectiveDate, a.NewExpiryDate, a.NewCeiling, WorkflowInstanceId = instance.Id });
        var who = (await repo.BuyerIdsAsync(c.Id)).ToList();
        if (a.CreatedBy is { } creator) who.Add(creator);
        if (c.CreatedBy is { } owner) who.Add(owner);
        await notifications.NotifyAsync(me.TenantId, who, "PURCHASE", $"Phụ lục {a.AppendixNo} – HĐ nguyên tắc {c.ContractNo} đã được duyệt",
            a.EffectiveDate is { } d ? $"Giá mới áp dụng cho đơn hàng đặt từ ngày {d:dd/MM/yyyy}." : null, "ctr.Appendix", a.Id);
    }

    public Task OnRejectedAsync(InstanceRow instance) => SetAsync(instance, AppendixStatus.Rejected);
    public Task OnReturnedAsync(InstanceRow instance) => SetAsync(instance, AppendixStatus.Draft);
    public Task OnCancelledAsync(InstanceRow instance) => SetAsync(instance, AppendixStatus.Draft);

    private async Task SetAsync(InstanceRow instance, string status)
    {
        var a = await repo.HeadAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Phụ lục", instance.DocumentId);
        await repo.SetStatusAsync(a.Id, AppendixStatus.Pending, status, me.UserId);
        await audit.WriteAsync("WORKFLOW_" + status, "ctr.Appendix", a.Id, new { a.Status }, new { Status = status, WorkflowInstanceId = instance.Id });
        if (status == AppendixStatus.Rejected && a.CreatedBy is { } creator)
            await notifications.NotifyAsync(me.TenantId, [creator], "CONTRACT", $"Phụ lục {a.AppendixNo} không được duyệt", null, "ctr.Appendix", a.Id);
    }
}
