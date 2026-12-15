using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Contracts;
using Conbase.Application.Purchasing;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

public static class ArInvoiceStatus
{
    public const string Draft = "DRAFT";
    public const string Posted = "POSTED";
    public const string Cancelled = "CANCELLED";
    public static readonly string[] All = [Draft, Posted, Cancelled];
}

public sealed class ArInvoiceQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public long? PartnerId { get; set; }
    public long? ContractId { get; set; }
    public long? PaymentClaimId { get; set; }
    /// <summary>CONTRACT: invoices for an investor contract; OTHER: other sales (no contract).</summary>
    public string? Kind { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
}

public sealed record ArInvoiceListItem(long Id, string? InvoiceSeries, string InvoiceNo, DateOnly InvoiceDate, long PartnerId, string PartnerName, long ProjectId,
    string ProjectCode, long? ContractId, string? ContractNo, long? PaymentClaimId, string? ClaimNo, decimal SubtotalAmount, decimal VatAmount,
    decimal TotalAmount, DateOnly? DueDate, string Status, long? ReceivableId, string? ReceivableNo);

/// <summary>
/// ContractValue / ContractInvoiced and ClaimGross / ClaimInvoiced: what may be invoiced and what other posted invoices already billed (before VAT, this
/// invoice excluded). Receivable*: only for other sales, whose receivable is created by the invoice.
/// </summary>
public sealed record ArInvoiceDetail(long Id, string? InvoiceSeries, string InvoiceNo, DateOnly InvoiceDate, long PartnerId, string PartnerName,
    string? PartnerTaxCode, long ProjectId, string ProjectCode, string ProjectName, long? ContractId, string? ContractNo, decimal? ContractValue,
    decimal? ContractVatRate, decimal? ContractInvoiced, long? PaymentClaimId, string? ClaimNo, int? ClaimPeriodNo, decimal? ClaimGross,
    decimal? ClaimInvoiced, decimal SubtotalAmount, decimal VatAmount, decimal TotalAmount, DateOnly? DueDate, string? Description, string Status,
    string? CancelReason, DateTime? PostedAt, string? PostedByName, long? ReceivableId, string? ReceivableNo, string? ReceivableStatus,
    decimal? ReceivableReceived, string RowVersion, DateTime CreatedAt, string? CreatedByName)
{
    public bool CanManage { get; init; }
}

/// <summary>Posted invoices in the period of the query (before VAT, output VAT) and certified investor claims not yet fully invoiced.</summary>
public sealed record ArInvoiceSummary(int Drafts, int Posted, decimal PostedSubtotal, decimal PostedVat, int UninvoicedClaims, decimal UninvoicedAmount);

/// <summary>A certified investor payment claim whose value of work (before VAT) is not fully covered by posted sales invoices.</summary>
public sealed record UninvoicedClaim(long ClaimId, string ClaimNo, int PeriodNo, DateOnly? CertifiedDate, long ContractId, string ContractNo, decimal VatRate,
    long ProjectId, string ProjectCode, long PartnerId, string PartnerName, decimal GrossAmount, decimal InvoicedSubtotal, decimal Remaining);

public sealed record ArInvoiceInput(long ProjectId, long PartnerId, long? ContractId, long? PaymentClaimId, string? InvoiceSeries, string? InvoiceNo,
    DateOnly? InvoiceDate, decimal SubtotalAmount, decimal VatAmount, DateOnly? DueDate, string? Description, string? RowVersion = null);

// persistence rows
public sealed record ArInvoiceRow(long Id, long CompanyId, string? InvoiceSeries, string InvoiceNo, DateOnly InvoiceDate, long PartnerId, long ProjectId,
    long? ContractId, long? PaymentClaimId, decimal SubtotalAmount, decimal VatAmount, decimal TotalAmount, DateOnly? DueDate, string Status,
    string? Description, long? CreatedBy)
{
    public string Label => string.IsNullOrEmpty(InvoiceSeries) ? InvoiceNo : $"{InvoiceSeries}/{InvoiceNo}";
}
public sealed record CleanArInvoice(long ProjectId, long PartnerId, long? ContractId, long? PaymentClaimId, string? InvoiceSeries, string InvoiceNo,
    DateOnly InvoiceDate, decimal SubtotalAmount, decimal VatAmount, DateOnly? DueDate, string? Description);
/// <summary>InvoicedSubtotal: posted invoices of the contract, before VAT, one invoice excluded.</summary>
public sealed record ArContractRef(long Id, long CompanyId, string ContractNo, string Direction, string Status, long ProjectId, long PartnerId,
    decimal CurrentValue, decimal VatRate, decimal InvoicedSubtotal);
/// <summary>InvoicedSubtotal: posted invoices of the claim, before VAT, one invoice excluded.</summary>
public sealed record ArClaimRef(long Id, long CompanyId, string ClaimNo, long ContractId, string Direction, string Status, int PeriodNo, decimal GrossAmount,
    decimal InvoicedSubtotal);

public interface IArInvoiceRepository
{
    Task<PagedResult<ArInvoiceListItem>> ListAsync(long tenantId, long companyId, ArInvoiceQuery q, ProjectScope scope, long userId);
    Task<ArInvoiceSummary> SummaryAsync(long tenantId, long companyId, ArInvoiceQuery q, ProjectScope scope, long userId);
    Task<IReadOnlyList<UninvoicedClaim>> UninvoicedClaimsAsync(long tenantId, long companyId, long? projectId, ProjectScope scope, long userId);
    Task<ArInvoiceRow?> RowAsync(long tenantId, long id, bool forUpdate = false);
    Task<ArInvoiceDetail?> GetAsync(long tenantId, long id);
    /// <summary>Series + number already used by another invoice of the company, cancelled ones included (a cancelled number is never reused).</summary>
    Task<bool> NumberExistsAsync(long companyId, string? series, string no, long? excludeId);
    Task<ArContractRef?> ContractAsync(long tenantId, long contractId, long? excludeInvoiceId, bool forUpdate = false);
    Task<ArClaimRef?> ClaimAsync(long tenantId, long claimId, long? excludeInvoiceId);
    Task<long> InsertAsync(long tenantId, long companyId, CleanArInvoice i, long userId);
    Task<bool> UpdateAsync(long id, CleanArInvoice i, byte[] rowVersion, long userId);
    Task<bool> SetPostedAsync(long id, long userId);
    Task<bool> SetCancelledAsync(long id, string reason, long userId);
    Task<long?> ReceivableIdAsync(long invoiceId);
}

/// <summary>
/// Sales invoices (hóa đơn bán ra / VAT đầu ra). An invoice for an investor contract bills work whose money is already owed through the contract's
/// receivables (certified claim, advance, retention release): it creates no receivable and no revenue posting; it may not bill more than the contract
/// value, nor more than the value of work of the claim it names (before VAT). An invoice without a contract is another sale: posting it creates the
/// receivable and the INCURRED revenue, both reversed on cancellation as long as nothing was received. Invoice numbers are never reused.
/// </summary>
public sealed class ArInvoiceService(IArInvoiceRepository repo, IFinanceRepository finance, IAcceptanceRepository projects, IContractRepository contracts,
    ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering, LedgerPoster ledger,
    IAdminRepository admin, IClock clock)
{
    public const int DefaultDueDays = 30;
    private static readonly string[] InvoiceableContract =
        [ContractStatus.Active, ContractStatus.Suspended, ContractStatus.Completed, ContractStatus.Liquidated, ContractStatus.Terminated];

    public async Task<PagedResult<ArInvoiceListItem>> ListAsync(ArInvoiceQuery q)
    {
        var scope = await ViewScopeAsync(q);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<ArInvoiceSummary> SummaryAsync(ArInvoiceQuery q)
    {
        var scope = await ViewScopeAsync(q);
        return await repo.SummaryAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<IReadOnlyList<UninvoicedClaim>> UninvoicedClaimsAsync(long? projectId)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.ReceivableView);
        var scope = await authz.GetProjectScopeAsync(Permissions.Finance.ReceivableView);
        return await repo.UninvoicedClaimsAsync(me.TenantId, me.CompanyId, projectId, scope, me.UserId);
    }

    public async Task<ArInvoiceDetail> GetAsync(long id)
    {
        await RowAsync(id, Permissions.Finance.ReceivableView);
        return await DetailAsync(id);
    }

    public async Task<ArInvoiceDetail> CreateAsync(ArInvoiceInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.ReceivableManage);
        await authz.EnsureProjectAccessAsync(input.ProjectId, Permissions.Finance.ReceivableManage);
        var id = await db.InTransactionAsync(async () =>
        {
            var clean = await ValidateAsync(input, null);
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, clean, me.UserId);
            await audit.WriteAsync("CREATE", "fin.ArInvoice", newId, null, clean);
            return newId;
        });
        return await DetailAsync(id);
    }

    public async Task<ArInvoiceDetail> UpdateAsync(long id, ArInvoiceInput input)
    {
        var row = await RowAsync(id, Permissions.Finance.ReceivableManage);
        if (row.Status != ArInvoiceStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa hóa đơn ở trạng thái Nháp.");
        if (input.ProjectId != row.ProjectId) await authz.EnsureProjectAccessAsync(input.ProjectId, Permissions.Finance.ReceivableManage);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var clean = await ValidateAsync(input, id);
            if (!await repo.UpdateAsync(id, clean, rv, me.UserId))
                throw new ConflictException("Hóa đơn đã được người khác cập nhật hoặc đã ghi sổ. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "fin.ArInvoice", id, row, clean);
        });
        return await DetailAsync(id);
    }

    /// <summary>
    /// Posts a draft: checks again, under the contract's row lock, that posted invoices do not exceed the contract value nor the claim's value of work.
    /// Another sale (no contract) gets its receivable (total incl. VAT) and its INCURRED revenue (before VAT).
    /// </summary>
    public async Task<ArInvoiceDetail> PostAsync(long id)
    {
        var row = await RowAsync(id, Permissions.Finance.ReceivableManage);
        if (row.Status != ArInvoiceStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ ghi sổ hóa đơn ở trạng thái Nháp.");
        await db.InTransactionAsync(async () =>
        {
            var inv = (await repo.RowAsync(me.TenantId, id, forUpdate: true))!;
            if (inv.Status != ArInvoiceStatus.Draft) throw new ConflictException("Hóa đơn vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            if (inv.InvoiceDate > clock.Today) throw ValidationException.For("invoiceDate", "Ngày hóa đơn không được ở tương lai.");
            if (await admin.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, inv.InvoiceDate))
                throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày hóa đơn {inv.InvoiceDate:dd/MM/yyyy} thuộc kỳ đã khóa sổ.");
            long? receivableId = null;
            if (inv.ContractId is { } contractId)
            {
                // the contract row lock serializes posting of every invoice of the contract (caps below)
                var c = (await repo.ContractAsync(me.TenantId, contractId, id, forUpdate: true))!;
                if (!InvoiceableContract.Contains(c.Status))
                    throw new BusinessRuleException("CONTRACT_NOT_INVOICEABLE", $"Hợp đồng {c.ContractNo} chưa hiệu lực hoặc đã hủy – không xuất hóa đơn.");
                // the claim's cap is the more precise message: checked first
                if (inv.PaymentClaimId is { } claimId) EnsureClaimCap((await repo.ClaimAsync(me.TenantId, claimId, id))!, inv.SubtotalAmount);
                EnsureContractCap(c, inv.SubtotalAmount);
            }
            else
            {
                var no = await numbering.NextAsync("RECEIVABLE", "CNPTH");
                receivableId = await finance.InsertReceivableAsync(me.TenantId, me.CompanyId, no, new ReceivableNew(inv.PartnerId, inv.ProjectId, null, "AR_INVOICE",
                    null, $"Hóa đơn bán ra {inv.Label}", inv.TotalAmount, inv.DueDate ?? inv.InvoiceDate.AddDays(DefaultDueDays), inv.Id), me.UserId);
                await ledger.PostAtAsync(me.TenantId, me.CompanyId, inv.InvoiceDate, [new LedgerPosting(inv.ProjectId, Ledger.Revenue, Ledger.Incurred, null,
                    inv.PartnerId, inv.SubtotalAmount, Ledger.SourceArInvoice, inv.Id, 0, $"Doanh thu theo hóa đơn bán ra {inv.Label}")]);
            }
            if (!await repo.SetPostedAsync(id, me.UserId)) throw new ConflictException("Hóa đơn vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("POST", "fin.ArInvoice", id, new { inv.Status }, new { Status = ArInvoiceStatus.Posted, receivableId });
        });
        return await DetailAsync(id);
    }

    /// <summary>
    /// Cancels a draft or a posted invoice. For another sale, its receivable is cancelled and its revenue reversed – refused once money was received.
    /// The invoice number stays used.
    /// </summary>
    public async Task<ArInvoiceDetail> CancelAsync(long id, string? reason)
    {
        var row = await RowAsync(id, Permissions.Finance.ReceivableManage);
        var why = AdminService.Required(reason, "reason", 1000);
        if (row.Status == ArInvoiceStatus.Cancelled) throw new BusinessRuleException("INVALID_STATUS", "Hóa đơn đã hủy.");
        await db.InTransactionAsync(async () =>
        {
            var inv = (await repo.RowAsync(me.TenantId, id, forUpdate: true))!;
            if (inv.Status == ArInvoiceStatus.Cancelled) throw new ConflictException("Hóa đơn vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            if (inv.Status == ArInvoiceStatus.Posted && inv.ContractId is null)
            {
                if (await repo.ReceivableIdAsync(id) is { } rid && !await finance.CancelReceivableAsync(rid, me.UserId))
                    throw new BusinessRuleException("RECEIVABLE_IN_USE", "Công nợ của hóa đơn đã có tiền thu – không thể hủy hóa đơn.");
                await ledger.ReverseAsync(me.CompanyId, Ledger.SourceArInvoice, id, $"Hủy hóa đơn bán ra {inv.Label}: {why}");
            }
            if (!await repo.SetCancelledAsync(id, why, me.UserId)) throw new ConflictException("Hóa đơn vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CANCEL", "fin.ArInvoice", id, new { inv.Status }, new { Status = ArInvoiceStatus.Cancelled, reason = why });
        });
        return await DetailAsync(id);
    }

    // ------------------------------------------------------------ helpers
    private async Task<ProjectScope> ViewScopeAsync(ArInvoiceQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.ReceivableView);
        if (q.Status is not null && !ArInvoiceStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (q.Kind is not (null or "CONTRACT" or "OTHER")) throw ValidationException.For("kind", "Loại hóa đơn không hợp lệ.");
        if (q.From is { } f && q.To is { } t && t < f) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
        return await authz.GetProjectScopeAsync(Permissions.Finance.ReceivableView);
    }

    private async Task<ArInvoiceRow> RowAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var row = await repo.RowAsync(me.TenantId, id);
        if (row is null || row.CompanyId != me.CompanyId) throw new NotFoundException("Hóa đơn bán ra", id);
        await authz.EnsureProjectAccessAsync(row.ProjectId, permission);
        return row;
    }

    private async Task<ArInvoiceDetail> DetailAsync(long id)
    {
        var d = (await repo.GetAsync(me.TenantId, id))!;
        var canManage = await authz.HasPermissionAsync(Permissions.Finance.ReceivableManage);
        if (canManage)
        {
            try { await authz.EnsureProjectAccessAsync(d.ProjectId, Permissions.Finance.ReceivableManage); }
            catch (Exception e) when (e is ForbiddenException or NotFoundException) { canManage = false; }
        }
        return d with { CanManage = canManage };
    }

    private static void EnsureContractCap(ArContractRef c, decimal subtotal)
    {
        if (c.CurrentValue > 0 && c.InvoicedSubtotal + subtotal > c.CurrentValue)
            throw new BusinessRuleException("INVOICE_EXCEEDS_CONTRACT",
                $"Tổng tiền hàng đã xuất hóa đơn ({c.InvoicedSubtotal + subtotal:N0}) vượt giá trị hợp đồng {c.ContractNo} ({c.CurrentValue:N0}, chưa VAT).");
    }

    private static void EnsureClaimCap(ArClaimRef claim, decimal subtotal)
    {
        if (claim.InvoicedSubtotal + subtotal > claim.GrossAmount)
            throw new BusinessRuleException("INVOICE_EXCEEDS_CLAIM",
                $"Tổng tiền hàng đã xuất hóa đơn cho hồ sơ {claim.ClaimNo} ({claim.InvoicedSubtotal + subtotal:N0}) vượt giá trị khối lượng của hồ sơ ({claim.GrossAmount:N0}, chưa VAT).");
    }

    private async Task<CleanArInvoice> ValidateAsync(ArInvoiceInput i, long? id)
    {
        var projectStatus = await projects.ProjectStatusAsync(me.TenantId, me.CompanyId, i.ProjectId) ?? throw ValidationException.For("projectId", "Dự án không tồn tại.");
        if (projectStatus is not (ProjectStatus.Active or ProjectStatus.Planning or ProjectStatus.OnHold or ProjectStatus.Completed))
            throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án đã đóng – không ghi nhận hóa đơn mới.");
        var partner = await contracts.PartnerAsync(me.TenantId, i.PartnerId) ?? throw ValidationException.For("partnerId", "Khách hàng không tồn tại.");
        if (!(partner.IsCustomer || partner.IsInvestor)) throw ValidationException.For("partnerId", "Đối tác không phải khách hàng / chủ đầu tư.");
        var no = AdminService.Required(i.InvoiceNo, "invoiceNo", 50);
        var series = AdminService.Optional(i.InvoiceSeries, "invoiceSeries", 20);
        var date = i.InvoiceDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("invoiceDate", "Ngày hóa đơn không được ở tương lai.");
        if (i.SubtotalAmount <= 0) throw ValidationException.For("subtotalAmount", "Tiền hàng phải > 0.");
        if (decimal.Round(i.SubtotalAmount, 0) != i.SubtotalAmount) throw ValidationException.For("subtotalAmount", "Tiền hàng phải là số đồng nguyên.");
        if (i.VatAmount < 0 || i.VatAmount > i.SubtotalAmount) throw ValidationException.For("vatAmount", "Tiền thuế phải từ 0 đến tiền hàng.");
        if (decimal.Round(i.VatAmount, 0) != i.VatAmount) throw ValidationException.For("vatAmount", "Tiền thuế phải là số đồng nguyên.");
        if (i.DueDate is { } due && due < date) throw ValidationException.For("dueDate", "Hạn thanh toán phải từ ngày hóa đơn.");
        if (i.PaymentClaimId is not null && i.ContractId is null) throw ValidationException.For("contractId", "Chọn hợp đồng của hồ sơ thanh toán.");
        if (await repo.NumberExistsAsync(me.CompanyId, series, no, id))
            throw new ConflictException($"Số hóa đơn {(series is null ? no : $"{series}/{no}")} đã được dùng (kể cả hóa đơn đã hủy).", "DUPLICATE_INVOICE");
        if (i.ContractId is { } contractId)
        {
            var c = await repo.ContractAsync(me.TenantId, contractId, id);
            if (c is null || c.CompanyId != me.CompanyId) throw ValidationException.For("contractId", "Hợp đồng không tồn tại.");
            if (c.Direction != "REVENUE") throw ValidationException.For("contractId", "Chỉ xuất hóa đơn cho hợp đồng với chủ đầu tư / tổng thầu.");
            if (c.ProjectId != i.ProjectId || c.PartnerId != i.PartnerId) throw ValidationException.For("contractId", "Hóa đơn phải cùng dự án và khách hàng với hợp đồng.");
            if (!InvoiceableContract.Contains(c.Status))
                throw new BusinessRuleException("CONTRACT_NOT_INVOICEABLE", $"Hợp đồng {c.ContractNo} chưa hiệu lực hoặc đã hủy – không xuất hóa đơn.");
            if (i.PaymentClaimId is { } claimId)
            {
                var claim = await repo.ClaimAsync(me.TenantId, claimId, id);
                if (claim is null || claim.CompanyId != me.CompanyId) throw ValidationException.For("paymentClaimId", "Hồ sơ thanh toán không tồn tại.");
                if (claim.ContractId != contractId || claim.Direction != "RECEIVABLE")
                    throw ValidationException.For("paymentClaimId", "Hồ sơ thanh toán không thuộc hợp đồng này.");
                if (claim.Status is not (ClaimStatus.Submitted or ClaimStatus.Certified))
                    throw new BusinessRuleException("CLAIM_NOT_SUBMITTED", $"Hồ sơ {claim.ClaimNo} chưa gửi chủ đầu tư hoặc đã bị từ chối / hủy.");
                EnsureClaimCap(claim, i.SubtotalAmount);
            }
            EnsureContractCap(c, i.SubtotalAmount);
        }
        return new CleanArInvoice(i.ProjectId, i.PartnerId, i.ContractId, i.PaymentClaimId, series, no, date, i.SubtotalAmount, i.VatAmount, i.DueDate,
            AdminService.Optional(i.Description, "description", 1000));
    }
}
