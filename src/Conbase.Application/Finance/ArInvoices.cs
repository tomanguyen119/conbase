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
    /// <summary>A posted invoice superseded by a posted replacement invoice.</summary>
    public const string Replaced = "REPLACED";
    public static readonly string[] All = [Draft, Posted, Cancelled, Replaced];
}

/// <summary>ORIGINAL: a normal invoice; ADJUSTMENT: hóa đơn điều chỉnh (signed amounts); REPLACEMENT: hóa đơn thay thế.</summary>
public static class ArInvoiceKind
{
    public const string Original = "ORIGINAL";
    public const string Adjustment = "ADJUSTMENT";
    public const string Replacement = "REPLACEMENT";
}

/// <summary>VAT rate codes of an invoice line: 0 / 5 / 8 / 10 %, KCT (không chịu thuế), KKKNT (không kê khai, tính nộp thuế), KHAC (VAT typed in).</summary>
public static class VatRateCode
{
    public static readonly string[] All = ["0", "5", "8", "10", "KCT", "KKKNT", "KHAC"];
    /// <summary>Order of the groups of the output VAT register.</summary>
    public static readonly string[] RegisterOrder = ["KCT", "KKKNT", "0", "5", "8", "10", "KHAC"];
    public static int? Percent(string code) => code switch { "5" => 5, "8" => 8, "10" => 10, _ => null };
    public static bool NoVat(string code) => code is "0" or "KCT" or "KKKNT";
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
    decimal TotalAmount, DateOnly? DueDate, string Status, long? ReceivableId, string? ReceivableNo, string InvoiceKind, long? OriginalInvoiceId);

/// <summary>
/// ContractValue / ContractInvoiced and ClaimGross / ClaimInvoiced: what may be invoiced and what other posted invoices already billed (before VAT, this
/// invoice excluded). Receivable*: only for other sales, whose receivable is created by the invoice.
/// </summary>
public sealed record ArInvoiceDetail(long Id, string? InvoiceSeries, string InvoiceNo, DateOnly InvoiceDate, long PartnerId, string PartnerName,
    string? PartnerTaxCode, long ProjectId, string ProjectCode, string ProjectName, long? ContractId, string? ContractNo, decimal? ContractValue,
    decimal? ContractVatRate, decimal? ContractInvoiced, long? PaymentClaimId, string? ClaimNo, int? ClaimPeriodNo, decimal? ClaimGross,
    decimal? ClaimInvoiced, decimal SubtotalAmount, decimal VatAmount, decimal TotalAmount, DateOnly? DueDate, string? Description, string Status,
    string? CancelReason, DateTime? PostedAt, string? PostedByName, long? ReceivableId, string? ReceivableNo, string? ReceivableStatus,
    decimal? ReceivableReceived, string RowVersion, DateTime CreatedAt, string? CreatedByName, string InvoiceKind, long? OriginalInvoiceId,
    string? OriginalSeries, string? OriginalNo, DateOnly? OriginalDate, string? AdjustmentReason, string? AgreementRef)
{
    public bool CanManage { get; init; }
    public IReadOnlyList<ArInvoiceLineDto> Lines { get; init; } = [];
    /// <summary>Adjustment and replacement invoices issued for this invoice (any status).</summary>
    public IReadOnlyList<ArInvoiceRelated> Related { get; init; } = [];
}

public sealed record ArInvoiceLineDto(long Id, int LineNo, string Description, string? UomName, decimal? Quantity, decimal? UnitPrice, decimal Amount,
    string VatRateCode, decimal VatAmount);
public sealed record ArInvoiceRelated(long Id, string InvoiceKind, string? InvoiceSeries, string InvoiceNo, DateOnly InvoiceDate, decimal SubtotalAmount,
    decimal VatAmount, decimal TotalAmount, string Status, string? AdjustmentReason);

/// <summary>One invoice's amounts at one VAT rate, as listed in the output VAT register (bảng kê hóa đơn bán ra).</summary>
public sealed record ArVatRegisterRow(string VatRateCode, long InvoiceId, string? InvoiceSeries, string InvoiceNo, DateOnly InvoiceDate, string InvoiceKind,
    string? OriginalSeries, string? OriginalNo, string PartnerName, string? PartnerTaxCode, string ProjectCode, decimal Amount, decimal VatAmount);
public sealed record ArVatRegisterGroup(string VatRateCode, IReadOnlyList<ArVatRegisterRow> Rows, decimal Amount, decimal VatAmount);
/// <summary>Posted invoices of the period (adjustments signed; replaced and cancelled ones left out), grouped by VAT rate.</summary>
public sealed record ArVatRegister(DateOnly From, DateOnly To, IReadOnlyList<ArVatRegisterGroup> Groups, decimal Amount, decimal VatAmount, int Invoices,
    string CompanyName, string? CompanyTaxCode, string? CompanyAddress);
public sealed record ArCompanyRef(string CompanyName, string? TaxCode, string? Address);

/// <summary>Posted invoices in the period of the query (before VAT, output VAT) and certified investor claims not yet fully invoiced.</summary>
public sealed record ArInvoiceSummary(int Drafts, int Posted, decimal PostedSubtotal, decimal PostedVat, int UninvoicedClaims, decimal UninvoicedAmount);

/// <summary>A certified investor payment claim whose value of work (before VAT) is not fully covered by posted sales invoices.</summary>
public sealed record UninvoicedClaim(long ClaimId, string ClaimNo, int PeriodNo, DateOnly? CertifiedDate, long ContractId, string ContractNo, decimal VatRate,
    long ProjectId, string ProjectCode, long PartnerId, string PartnerName, decimal GrossAmount, decimal InvoicedSubtotal, decimal Remaining);

public sealed record ArInvoiceInput(long ProjectId, long PartnerId, long? ContractId, long? PaymentClaimId, string? InvoiceSeries, string? InvoiceNo,
    DateOnly? InvoiceDate, decimal SubtotalAmount, decimal VatAmount, DateOnly? DueDate, string? Description, string? RowVersion = null,
    IReadOnlyList<ArInvoiceLineInput>? Lines = null, string? AdjustmentReason = null, string? AgreementRef = null);

/// <summary>
/// One line. VatAmount is read only for rate KHAC: for 5 / 8 / 10 % it is computed (rounded to whole dong) and for 0 / KCT / KKKNT it is 0.
/// Quantity × unit price, when both are given, must equal the amount (rounded to whole dong).
/// </summary>
public sealed record ArInvoiceLineInput(string? Description, string? UomName, decimal? Quantity, decimal? UnitPrice, decimal Amount, string? VatRateCode,
    decimal? VatAmount = null);

// persistence rows
public sealed record ArInvoiceRow(long Id, long CompanyId, string? InvoiceSeries, string InvoiceNo, DateOnly InvoiceDate, long PartnerId, long ProjectId,
    long? ContractId, long? PaymentClaimId, decimal SubtotalAmount, decimal VatAmount, decimal TotalAmount, DateOnly? DueDate, string Status,
    string? Description, long? CreatedBy, string InvoiceKind, long? OriginalInvoiceId)
{
    public string Label => string.IsNullOrEmpty(InvoiceSeries) ? InvoiceNo : $"{InvoiceSeries}/{InvoiceNo}";
}
public sealed record CleanArInvoice(long ProjectId, long PartnerId, long? ContractId, long? PaymentClaimId, string? InvoiceSeries, string InvoiceNo,
    DateOnly InvoiceDate, decimal SubtotalAmount, decimal VatAmount, DateOnly? DueDate, string? Description, string InvoiceKind, long? OriginalInvoiceId,
    string? AdjustmentReason, string? AgreementRef, IReadOnlyList<CleanArLine> Lines);
public sealed record CleanArLine(int LineNo, string Description, string? UomName, decimal? Quantity, decimal? UnitPrice, decimal Amount, string VatRateCode,
    decimal VatAmount);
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
    Task<IReadOnlyList<ArInvoiceLineDto>> LinesAsync(long invoiceId);
    Task<IReadOnlyList<ArInvoiceRelated>> RelatedAsync(long invoiceId);
    Task ReplaceLinesAsync(long tenantId, long invoiceId, IReadOnlyList<CleanArLine> lines);
    /// <summary>Sums of the posted adjustments of an invoice, one excluded.</summary>
    Task<(decimal Subtotal, decimal Vat, int Count)> PostedAdjustmentsAsync(long originalId, long? excludeId);
    /// <summary>A replacement of the invoice that is not cancelled, if any.</summary>
    Task<long?> OpenReplacementAsync(long originalId, long? excludeId);
    Task<bool> SetReplacedAsync(long id, long userId);
    Task<ArCompanyRef> CompanyAsync(long companyId);
    Task<IReadOnlyList<ArVatRegisterRow>> VatRegisterAsync(long tenantId, long companyId, DateOnly from, DateOnly to, long? projectId, ProjectScope scope,
        long userId);
}


/// <summary>
/// Sales invoices (hóa đơn bán ra / VAT đầu ra). An invoice for an investor contract bills work whose money is already owed through the contract's
/// receivables (certified claim, advance, retention release): it creates no receivable and no revenue posting; it may not bill more than the contract
/// value, nor more than the value of work of the claim it names (before VAT). An invoice without a contract is another sale: posting it creates the
/// receivable and the INCURRED revenue, both reversed on cancellation as long as nothing was received. Invoice numbers are never reused.
/// An invoice has one or more lines (header amounts = sums of the lines). A posted invoice is corrected by an adjustment invoice (signed amounts, the
/// net of the invoice and its adjustments never below zero) or replaced by a replacement invoice (the original becomes REPLACED when it is posted).
/// </summary>
public sealed class ArInvoiceService(IArInvoiceRepository repo, IFinanceRepository finance, IAcceptanceRepository projects, IContractRepository contracts,
    ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering, LedgerPoster ledger,
    IAdminRepository admin, IClock clock)
{
    public const int DefaultDueDays = 30;
    public const int MaxLines = 200;
    public const int MaxRegisterDays = 366;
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

    /// <summary>Output VAT register of the period: posted invoices (adjustments signed), grouped by VAT rate, within the user's project scope.</summary>
    public async Task<ArVatRegister> VatRegisterAsync(DateOnly? from, DateOnly? to, long? projectId)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.ReceivableView);
        if (from is null) throw ValidationException.For("from", "Chọn từ ngày.");
        if (to is null) throw ValidationException.For("to", "Chọn đến ngày.");
        if (to < from) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
        if (to.Value.DayNumber - from.Value.DayNumber >= MaxRegisterDays) throw ValidationException.For("to", "Bảng kê tối đa 1 năm.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Finance.ReceivableView);
        var rows = await repo.VatRegisterAsync(me.TenantId, me.CompanyId, from.Value, to.Value, projectId, scope, me.UserId);
        var groups = VatRateCode.RegisterOrder
            .Select(code => rows.Where(r => r.VatRateCode == code).ToList())
            .Where(g => g.Count > 0)
            .Select(g => new ArVatRegisterGroup(g[0].VatRateCode, g, g.Sum(r => r.Amount), g.Sum(r => r.VatAmount)))
            .ToList();
        var company = await repo.CompanyAsync(me.CompanyId);
        return new ArVatRegister(from.Value, to.Value, groups, rows.Sum(r => r.Amount), rows.Sum(r => r.VatAmount), rows.Select(r => r.InvoiceId).Distinct().Count(),
            company.CompanyName, company.TaxCode, company.Address);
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
            var clean = await ValidateAsync(input, null, ArInvoiceKind.Original, null);
            return await InsertAsync(clean);
        });
        return await DetailAsync(id);
    }

    /// <summary>Drafts an adjustment invoice for a posted invoice: same customer, project, contract and claim as the invoice it adjusts.</summary>
    public Task<ArInvoiceDetail> CreateAdjustmentAsync(long originalId, ArInvoiceInput input) => CreateDerivedAsync(originalId, ArInvoiceKind.Adjustment, input);

    /// <summary>Drafts a replacement invoice for a posted invoice that has no posted adjustment and no other open replacement.</summary>
    public Task<ArInvoiceDetail> CreateReplacementAsync(long originalId, ArInvoiceInput input) => CreateDerivedAsync(originalId, ArInvoiceKind.Replacement, input);

    private async Task<ArInvoiceDetail> CreateDerivedAsync(long originalId, string kind, ArInvoiceInput input)
    {
        await RowAsync(originalId, Permissions.Finance.ReceivableManage);
        var id = await db.InTransactionAsync(async () =>
        {
            var orig = (await repo.RowAsync(me.TenantId, originalId, forUpdate: true))!;
            await EnsureCanDeriveAsync(orig, kind, null);
            var clean = await ValidateAsync(input, null, kind, orig);
            return await InsertAsync(clean);
        });
        return await DetailAsync(id);
    }

    private async Task<long> InsertAsync(CleanArInvoice clean)
    {
        var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, clean, me.UserId);
        await repo.ReplaceLinesAsync(me.TenantId, newId, clean.Lines);
        await audit.WriteAsync("CREATE", "fin.ArInvoice", newId, null, clean);
        return newId;
    }

    public async Task<ArInvoiceDetail> UpdateAsync(long id, ArInvoiceInput input)
    {
        var row = await RowAsync(id, Permissions.Finance.ReceivableManage);
        if (row.Status != ArInvoiceStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa hóa đơn ở trạng thái Nháp.");
        if (row.InvoiceKind == ArInvoiceKind.Original && input.ProjectId != row.ProjectId)
            await authz.EnsureProjectAccessAsync(input.ProjectId, Permissions.Finance.ReceivableManage);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            ArInvoiceRow? orig = null;
            if (row.OriginalInvoiceId is { } oid)
            {
                orig = (await repo.RowAsync(me.TenantId, oid, forUpdate: true))!;
                await EnsureCanDeriveAsync(orig, row.InvoiceKind, id);
            }
            var clean = await ValidateAsync(input, id, row.InvoiceKind, orig);
            if (!await repo.UpdateAsync(id, clean, rv, me.UserId))
                throw new ConflictException("Hóa đơn đã được người khác cập nhật hoặc đã ghi sổ. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceLinesAsync(me.TenantId, id, clean.Lines);
            await audit.WriteAsync("UPDATE", "fin.ArInvoice", id, row, clean);
        });
        return await DetailAsync(id);
    }

    /// <summary>
    /// Posts a draft: checks again, under the contract's row lock, that posted invoices do not exceed the contract value nor the claim's value of work.
    /// Another sale (no contract) gets its receivable (total incl. VAT) and its INCURRED revenue (before VAT). An adjustment of another sale raises
    /// the receivable by a new receivable (increase) or lowers the adjusted invoice's receivable (decrease, never below what was received), and posts
    /// its signed revenue. A replacement moves the original to REPLACED (for another sale: its receivable cancelled – refused once money was received –
    /// and its revenue reversed) before being posted like a new invoice.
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
            ArInvoiceRow? orig = null;
            if (inv.OriginalInvoiceId is { } oid)
            {
                orig = (await repo.RowAsync(me.TenantId, oid, forUpdate: true))!;
                await EnsureCanDeriveAsync(orig, inv.InvoiceKind, id);
                if (inv.InvoiceDate < orig.InvoiceDate)
                    throw ValidationException.For("invoiceDate", $"Ngày hóa đơn phải từ ngày của hóa đơn {orig.Label} ({orig.InvoiceDate:dd/MM/yyyy}).");
            }
            if (inv.InvoiceKind == ArInvoiceKind.Adjustment) await EnsureNetNotNegativeAsync(orig!, inv.SubtotalAmount, inv.VatAmount, id);
            if (inv.InvoiceKind == ArInvoiceKind.Replacement)
            {
                if (orig!.ContractId is null)
                {
                    if (await repo.ReceivableIdAsync(orig.Id) is { } rid && !await finance.CancelReceivableAsync(rid, me.UserId))
                        throw new BusinessRuleException("RECEIVABLE_IN_USE",
                            $"Công nợ của hóa đơn {orig.Label} đã có tiền thu – không thay thế được. Lập hóa đơn điều chỉnh thay vì thay thế.");
                    await ledger.ReverseAsync(me.CompanyId, Ledger.SourceArInvoice, orig.Id, $"Hóa đơn {orig.Label} bị thay thế bởi {inv.Label}");
                }
                if (!await repo.SetReplacedAsync(orig.Id, me.UserId))
                    throw new ConflictException("Hóa đơn bị thay thế vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
                await audit.WriteAsync("REPLACE", "fin.ArInvoice", orig.Id, new { orig.Status }, new { Status = ArInvoiceStatus.Replaced, replacementId = id });
            }
            long? receivableId = null;
            if (inv.ContractId is { } contractId)
            {
                // the contract row lock serializes posting of every invoice of the contract (caps below)
                var c = (await repo.ContractAsync(me.TenantId, contractId, id, forUpdate: true))!;
                if (!InvoiceableContract.Contains(c.Status))
                    throw new BusinessRuleException("CONTRACT_NOT_INVOICEABLE", $"Hợp đồng {c.ContractNo} chưa hiệu lực hoặc đã hủy – không xuất hóa đơn.");
                // the claim's cap is the more precise message: checked first; a decrease never breaks a cap
                if (inv.SubtotalAmount > 0)
                {
                    if (inv.PaymentClaimId is { } claimId) EnsureClaimCap((await repo.ClaimAsync(me.TenantId, claimId, id))!, inv.SubtotalAmount);
                    EnsureContractCap(c, inv.SubtotalAmount);
                }
            }
            else if (inv.InvoiceKind == ArInvoiceKind.Adjustment && inv.TotalAmount < 0)
            {
                var rid = await repo.ReceivableIdAsync(orig!.Id)
                    ?? throw new BusinessRuleException("RECEIVABLE_NOT_FOUND", $"Không tìm thấy công nợ của hóa đơn {orig.Label}.");
                if (!await finance.ChangeReceivableAmountAsync(rid, inv.TotalAmount, me.UserId))
                    throw new BusinessRuleException("RECEIVABLE_BELOW_RECEIVED",
                        $"Giảm {-inv.TotalAmount:N0} làm công nợ của hóa đơn {orig.Label} thấp hơn số đã thu hoặc bằng 0. Lập phiếu hoàn trả trước, hoặc hủy / thay thế hóa đơn.");
                await PostRevenueAsync(inv);
            }
            else
            {
                if (inv.TotalAmount > 0)
                {
                    var no = await numbering.NextAsync("RECEIVABLE", "CNPTH");
                    var what = inv.InvoiceKind switch
                    {
                        ArInvoiceKind.Adjustment => $"Hóa đơn điều chỉnh tăng {inv.Label} cho hóa đơn {orig!.Label}",
                        ArInvoiceKind.Replacement => $"Hóa đơn bán ra {inv.Label} (thay thế {orig!.Label})",
                        _ => $"Hóa đơn bán ra {inv.Label}",
                    };
                    receivableId = await finance.InsertReceivableAsync(me.TenantId, me.CompanyId, no, new ReceivableNew(inv.PartnerId, inv.ProjectId, null,
                        "AR_INVOICE", null, what, inv.TotalAmount, inv.DueDate ?? inv.InvoiceDate.AddDays(DefaultDueDays), inv.Id), me.UserId);
                }
                await PostRevenueAsync(inv);
            }
            if (!await repo.SetPostedAsync(id, me.UserId)) throw new ConflictException("Hóa đơn vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("POST", "fin.ArInvoice", id, new { inv.Status }, new { Status = ArInvoiceStatus.Posted, receivableId });
        });
        return await DetailAsync(id);
    }

    private Task PostRevenueAsync(ArInvoiceRow inv) => inv.SubtotalAmount == 0 ? Task.CompletedTask
        : ledger.PostAtAsync(me.TenantId, me.CompanyId, inv.InvoiceDate, [new LedgerPosting(inv.ProjectId, Ledger.Revenue, Ledger.Incurred, null,
            inv.PartnerId, inv.SubtotalAmount, Ledger.SourceArInvoice, inv.Id, 0,
            inv.InvoiceKind == ArInvoiceKind.Adjustment ? $"Doanh thu điều chỉnh theo hóa đơn {inv.Label}" : $"Doanh thu theo hóa đơn bán ra {inv.Label}")]);

    /// <summary>
    /// Cancels a draft or a posted invoice. For another sale, its receivable is cancelled and its revenue reversed – refused once money was received.
    /// A posted invoice with posted adjustments, a replaced invoice and a posted replacement cannot be cancelled. Cancelling a posted decrease
    /// adjustment restores the adjusted invoice's receivable. The invoice number stays used.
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
            if (inv.Status == ArInvoiceStatus.Replaced)
                throw new BusinessRuleException("INVALID_STATUS", $"Hóa đơn {inv.Label} đã bị thay thế – không hủy được.");
            if (inv.Status == ArInvoiceStatus.Posted)
            {
                if (inv.InvoiceKind == ArInvoiceKind.Replacement)
                    throw new BusinessRuleException("INVALID_STATUS", "Hóa đơn thay thế đã ghi sổ không hủy được – lập hóa đơn điều chỉnh hoặc thay thế khác.");
                if ((await repo.PostedAdjustmentsAsync(id, null)).Count > 0)
                    throw new BusinessRuleException("HAS_ADJUSTMENTS", $"Hóa đơn {inv.Label} đã có hóa đơn điều chỉnh ghi sổ – hủy các hóa đơn điều chỉnh trước.");
                if (inv.InvoiceKind == ArInvoiceKind.Adjustment && inv.SubtotalAmount < 0 && inv.ContractId is { } contractId)
                {
                    // cancelling a decrease raises what is invoiced again: the caps still hold
                    var c = (await repo.ContractAsync(me.TenantId, contractId, id, forUpdate: true))!;
                    if (inv.PaymentClaimId is { } claimId) EnsureClaimCap((await repo.ClaimAsync(me.TenantId, claimId, id))!, 0);
                    EnsureContractCap(c, 0);
                }
                if (inv.ContractId is null)
                {
                    if (inv.InvoiceKind == ArInvoiceKind.Adjustment && inv.TotalAmount < 0)
                    {
                        if (await repo.ReceivableIdAsync(inv.OriginalInvoiceId!.Value) is not { } rid
                            || !await finance.ChangeReceivableAmountAsync(rid, -inv.TotalAmount, me.UserId))
                            throw new BusinessRuleException("RECEIVABLE_IN_USE", "Không khôi phục được công nợ của hóa đơn được điều chỉnh.");
                    }
                    else if (await repo.ReceivableIdAsync(id) is { } rid && !await finance.CancelReceivableAsync(rid, me.UserId))
                        throw new BusinessRuleException("RECEIVABLE_IN_USE", "Công nợ của hóa đơn đã có tiền thu – không thể hủy hóa đơn.");
                    await ledger.ReverseAsync(me.CompanyId, Ledger.SourceArInvoice, id, $"Hủy hóa đơn bán ra {inv.Label}: {why}");
                }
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
        return d with { CanManage = canManage, Lines = await repo.LinesAsync(id), Related = await repo.RelatedAsync(id) };
    }

    /// <summary>The invoice adjusted / replaced must be posted and not itself an adjustment; a replacement needs no posted adjustment and no other open replacement.</summary>
    private async Task EnsureCanDeriveAsync(ArInvoiceRow orig, string kind, long? excludeId)
    {
        if (orig.CompanyId != me.CompanyId) throw new NotFoundException("Hóa đơn bán ra", orig.Id);
        var what = kind == ArInvoiceKind.Adjustment ? "điều chỉnh" : "thay thế";
        if (orig.Status != ArInvoiceStatus.Posted)
            throw new BusinessRuleException("ORIGINAL_NOT_POSTED", $"Chỉ {what} hóa đơn đã ghi sổ (hóa đơn {orig.Label} đang ở trạng thái khác).");
        if (orig.InvoiceKind == ArInvoiceKind.Adjustment)
            throw new BusinessRuleException("ORIGINAL_IS_ADJUSTMENT", $"Không {what} một hóa đơn điều chỉnh – {what} hóa đơn gốc.");
        if (kind == ArInvoiceKind.Replacement)
        {
            if ((await repo.PostedAdjustmentsAsync(orig.Id, null)).Count > 0)
                throw new BusinessRuleException("HAS_ADJUSTMENTS", $"Hóa đơn {orig.Label} đã có hóa đơn điều chỉnh ghi sổ – không thay thế được, lập thêm hóa đơn điều chỉnh.");
            if (await repo.OpenReplacementAsync(orig.Id, excludeId) is not null)
                throw new ConflictException($"Hóa đơn {orig.Label} đã có hóa đơn thay thế (nháp hoặc đã ghi sổ).", "REPLACEMENT_EXISTS");
        }
    }

    /// <summary>The adjusted invoice plus its posted adjustments plus this one never goes below zero (before VAT, and VAT).</summary>
    private async Task EnsureNetNotNegativeAsync(ArInvoiceRow orig, decimal subtotal, decimal vat, long? excludeId)
    {
        var adj = await repo.PostedAdjustmentsAsync(orig.Id, excludeId);
        var netSub = orig.SubtotalAmount + adj.Subtotal + subtotal;
        var netVat = orig.VatAmount + adj.Vat + vat;
        if (netSub < 0) throw new BusinessRuleException("ADJUSTMENT_BELOW_ZERO", $"Điều chỉnh giảm vượt tiền hàng còn lại của hóa đơn {orig.Label} ({orig.SubtotalAmount + adj.Subtotal:N0}).");
        if (netVat < 0) throw new BusinessRuleException("ADJUSTMENT_BELOW_ZERO", $"Điều chỉnh giảm vượt tiền thuế còn lại của hóa đơn {orig.Label} ({orig.VatAmount + adj.Vat:N0}).");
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

    /// <summary>VAT of an amount at a percent, rounded to whole dong half away from zero (a decrease gives a negative VAT).</summary>
    public static decimal VatOf(decimal amount, int percent) => decimal.Round(amount * percent / 100m, 0, MidpointRounding.AwayFromZero);

    /// <summary>The rate code header amounts match (10 / 8 / 5 %, 0 when no VAT), else KHAC – for an invoice entered without lines.</summary>
    public static string DeriveRateCode(decimal subtotal, decimal vat)
    {
        if (vat == 0) return "0";
        foreach (var p in new[] { 10, 8, 5 }) if (subtotal != 0 && VatOf(subtotal, p) == vat) return p.ToString();
        return "KHAC";
    }

    /// <summary>
    /// Checks and normalizes the lines (VAT computed for 5 / 8 / 10 %, 0 for 0 / KCT / KKKNT, typed for KHAC). Without lines, one line is made
    /// from the header amounts. An adjustment's lines are signed; other invoices' lines are amounts (a negative line is a discount).
    /// </summary>
    public static IReadOnlyList<CleanArLine> NormalizeLines(string kind, IReadOnlyList<ArInvoiceLineInput>? lines, decimal subtotal, decimal vat, string? description)
    {
        var adjustment = kind == ArInvoiceKind.Adjustment;
        if (lines is null || lines.Count == 0)
        {
            var desc = string.IsNullOrWhiteSpace(description) ? "Hàng hóa, dịch vụ" : description.Trim();
            if (desc.Length > 500) desc = desc[..500];
            return [new CleanArLine(1, desc, null, null, null, subtotal, DeriveRateCode(subtotal, vat), vat)];
        }
        if (lines.Count > MaxLines) throw ValidationException.For("lines", $"Tối đa {MaxLines} dòng hàng.");
        var result = new List<CleanArLine>(lines.Count);
        for (var n = 0; n < lines.Count; n++)
        {
            var l = lines[n];
            string F(string field) => $"lines[{n}].{field}";
            var desc = AdminService.Required(l.Description, F("description"), 500);
            var uom = AdminService.Optional(l.UomName, F("uomName"), 50);
            if (l.Quantity is { } q && (!adjustment && q < 0 || decimal.Round(q, 4) != q)) throw ValidationException.For(F("quantity"), "Số lượng không hợp lệ.");
            if (l.UnitPrice is { } up && (up < 0 || decimal.Round(up, 2) != up)) throw ValidationException.For(F("unitPrice"), "Đơn giá không hợp lệ.");
            if (decimal.Round(l.Amount, 0) != l.Amount) throw ValidationException.For(F("amount"), "Thành tiền phải là số đồng nguyên.");
            if (l.Quantity is { } qq && l.UnitPrice is { } pp && decimal.Round(qq * pp, 0, MidpointRounding.AwayFromZero) != l.Amount)
                throw ValidationException.For(F("amount"), "Thành tiền phải bằng số lượng × đơn giá (làm tròn đến đồng).");
            var code = l.VatRateCode?.Trim().ToUpperInvariant() ?? "";
            if (!VatRateCode.All.Contains(code)) throw ValidationException.For(F("vatRateCode"), "Chọn thuế suất.");
            decimal lineVat;
            if (VatRateCode.Percent(code) is { } pct) lineVat = VatOf(l.Amount, pct);
            else if (VatRateCode.NoVat(code)) lineVat = 0;
            else
            {
                lineVat = l.VatAmount ?? 0;
                if (decimal.Round(lineVat, 0) != lineVat) throw ValidationException.For(F("vatAmount"), "Tiền thuế phải là số đồng nguyên.");
                if (l.Amount != 0 && Math.Abs(lineVat) > Math.Abs(l.Amount)) throw ValidationException.For(F("vatAmount"), "Tiền thuế không được lớn hơn thành tiền.");
                if (!adjustment && lineVat < 0) throw ValidationException.For(F("vatAmount"), "Tiền thuế phải ≥ 0.");
            }
            if (l.Amount == 0 && lineVat == 0) throw ValidationException.For(F("amount"), "Dòng hàng chưa có số tiền.");
            if (l.Amount == 0 && !adjustment) throw ValidationException.For(F("amount"), "Thành tiền phải khác 0.");
            result.Add(new CleanArLine(n + 1, desc, uom, l.Quantity, l.UnitPrice, l.Amount, code, lineVat));
        }
        return result;
    }

    private async Task<CleanArInvoice> ValidateAsync(ArInvoiceInput i, long? id, string kind, ArInvoiceRow? orig)
    {
        // an adjustment / replacement keeps the customer, project, contract and claim of the invoice it corrects
        var projectId = orig?.ProjectId ?? i.ProjectId;
        var partnerId = orig?.PartnerId ?? i.PartnerId;
        var contractRef = orig is null ? i.ContractId : orig.ContractId;
        var claimRef = orig is null ? i.PaymentClaimId : orig.PaymentClaimId;
        var projectStatus = await projects.ProjectStatusAsync(me.TenantId, me.CompanyId, projectId) ?? throw ValidationException.For("projectId", "Dự án không tồn tại.");
        if (projectStatus is not (ProjectStatus.Active or ProjectStatus.Planning or ProjectStatus.OnHold or ProjectStatus.Completed))
            throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án đã đóng – không ghi nhận hóa đơn mới.");
        var partner = await contracts.PartnerAsync(me.TenantId, partnerId) ?? throw ValidationException.For("partnerId", "Khách hàng không tồn tại.");
        if (orig is null && !(partner.IsCustomer || partner.IsInvestor)) throw ValidationException.For("partnerId", "Đối tác không phải khách hàng / chủ đầu tư.");
        var no = AdminService.Required(i.InvoiceNo, "invoiceNo", 50);
        var series = AdminService.Optional(i.InvoiceSeries, "invoiceSeries", 20);
        var date = i.InvoiceDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("invoiceDate", "Ngày hóa đơn không được ở tương lai.");
        if (orig is not null && date < orig.InvoiceDate)
            throw ValidationException.For("invoiceDate", $"Ngày hóa đơn phải từ ngày của hóa đơn {orig.Label} ({orig.InvoiceDate:dd/MM/yyyy}).");
        var description = AdminService.Optional(i.Description, "description", 1000);
        var lines = NormalizeLines(kind, i.Lines, i.SubtotalAmount, i.VatAmount, description);
        var hasLines = i.Lines is { Count: > 0 };
        var subtotal = hasLines ? lines.Sum(l => l.Amount) : i.SubtotalAmount;
        var vat = hasLines ? lines.Sum(l => l.VatAmount) : i.VatAmount;
        var amountField = hasLines ? "lines" : "subtotalAmount";
        if (decimal.Round(subtotal, 0) != subtotal) throw ValidationException.For(amountField, "Tiền hàng phải là số đồng nguyên.");
        if (decimal.Round(vat, 0) != vat) throw ValidationException.For(hasLines ? "lines" : "vatAmount", "Tiền thuế phải là số đồng nguyên.");
        string? reason = null, agreement = null;
        if (kind == ArInvoiceKind.Adjustment)
        {
            if (subtotal == 0 && vat == 0) throw ValidationException.For(amountField, "Hóa đơn điều chỉnh phải có số tiền tăng hoặc giảm.");
            if (Math.Abs(vat) > Math.Abs(subtotal) && subtotal != 0) throw ValidationException.For(hasLines ? "lines" : "vatAmount", "Tiền thuế điều chỉnh không được lớn hơn tiền hàng điều chỉnh.");
            await EnsureNetNotNegativeAsync(orig!, subtotal, vat, id);
        }
        else
        {
            if (subtotal <= 0) throw ValidationException.For(amountField, "Tiền hàng phải > 0.");
            if (vat < 0 || vat > subtotal) throw ValidationException.For(hasLines ? "lines" : "vatAmount", "Tiền thuế phải từ 0 đến tiền hàng.");
        }
        if (kind != ArInvoiceKind.Original)
        {
            reason = AdminService.Required(i.AdjustmentReason, "adjustmentReason", 1000);
            agreement = AdminService.Optional(i.AgreementRef, "agreementRef", 200);
        }
        if (i.DueDate is { } due && due < date) throw ValidationException.For("dueDate", "Hạn thanh toán phải từ ngày hóa đơn.");
        if (claimRef is not null && contractRef is null) throw ValidationException.For("contractId", "Chọn hợp đồng của hồ sơ thanh toán.");
        if (await repo.NumberExistsAsync(me.CompanyId, series, no, id))
            throw new ConflictException($"Số hóa đơn {(series is null ? no : $"{series}/{no}")} đã được dùng (kể cả hóa đơn đã hủy).", "DUPLICATE_INVOICE");
        if (contractRef is { } contractId)
        {
            var c = await repo.ContractAsync(me.TenantId, contractId, id);
            if (c is null || c.CompanyId != me.CompanyId) throw ValidationException.For("contractId", "Hợp đồng không tồn tại.");
            if (c.Direction != "REVENUE") throw ValidationException.For("contractId", "Chỉ xuất hóa đơn cho hợp đồng với chủ đầu tư / tổng thầu.");
            if (c.ProjectId != projectId || c.PartnerId != partnerId) throw ValidationException.For("contractId", "Hóa đơn phải cùng dự án và khách hàng với hợp đồng.");
            if (!InvoiceableContract.Contains(c.Status))
                throw new BusinessRuleException("CONTRACT_NOT_INVOICEABLE", $"Hợp đồng {c.ContractNo} chưa hiệu lực hoặc đã hủy – không xuất hóa đơn.");
            // a replacement takes the place of its original, still counted as posted until the replacement is posted
            var replacedSubtotal = kind == ArInvoiceKind.Replacement ? orig!.SubtotalAmount : 0;
            if (claimRef is { } claimId)
            {
                var claim = await repo.ClaimAsync(me.TenantId, claimId, id);
                if (claim is null || claim.CompanyId != me.CompanyId) throw ValidationException.For("paymentClaimId", "Hồ sơ thanh toán không tồn tại.");
                if (claim.ContractId != contractId || claim.Direction != "RECEIVABLE")
                    throw ValidationException.For("paymentClaimId", "Hồ sơ thanh toán không thuộc hợp đồng này.");
                if (orig is null && claim.Status is not (ClaimStatus.Submitted or ClaimStatus.Certified))
                    throw new BusinessRuleException("CLAIM_NOT_SUBMITTED", $"Hồ sơ {claim.ClaimNo} chưa gửi chủ đầu tư hoặc đã bị từ chối / hủy.");
                if (subtotal > 0) EnsureClaimCap(claim with { InvoicedSubtotal = claim.InvoicedSubtotal - replacedSubtotal }, subtotal);
            }
            if (subtotal > 0) EnsureContractCap(c with { InvoicedSubtotal = c.InvoicedSubtotal - replacedSubtotal }, subtotal);
        }
        return new CleanArInvoice(projectId, partnerId, contractRef, claimRef, series, no, date, subtotal, vat, i.DueDate, description, kind, orig?.Id, reason,
            agreement, lines);
    }
}
