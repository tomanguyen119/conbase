using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Purchasing;
using Conbase.Application.Rfqs;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Contracts;

public sealed class ContractQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public string? Direction { get; set; }
    public string? ContractType { get; set; }
    public long? PartnerId { get; set; }
}

public sealed record ContractListItem(long Id, string ContractNo, string ContractName, string ContractType, string Direction, long ProjectId, string ProjectCode,
    string ProjectName, long PartnerId, string PartnerName, DateOnly? SignedDate, DateOnly? ExpiryDate, decimal OriginalValue, decimal ApprovedVariationValue,
    decimal CurrentValue, string CurrencyCode, string Status, bool IsFramework = false);

public sealed record ContractLineDto(long Id, long BoqItemId, string ItemNo, string Description, string? UomCode, decimal ContractQuantity, decimal VariationQuantity,
    decimal UnitPrice, decimal Amount, decimal AcceptedQuantity);
public sealed record PaymentTermDto(long Id, int TermNo, string Description, string TermType, decimal? Percent, decimal? Amount, int? DueDays, DateOnly? PlannedDate);
public sealed record GuaranteeDto(long Id, string GuaranteeType, string IssuingBank, string GuaranteeNo, decimal Amount, DateOnly IssueDate, DateOnly ExpiryDate,
    string Status, bool IsExpired, int DaysToExpiry);
public sealed record VariationSummaryDto(long Id, string VariationNo, string Title, string VariationType, decimal ProposedAmount, decimal? ApprovedAmount,
    int TimeImpactDays, string Status, long? WorkflowInstanceId, DateTime CreatedAt);
public sealed record AppendixDto(long Id, string AppendixNo, string AppendixType, DateOnly? SignedDate, decimal ValueChange, DateOnly? NewExpiryDate,
    string? Description, string Status, DateOnly? EffectiveDate, decimal? NewCeiling);

public sealed record ContractDetail(long Id, string ContractNo, string ContractName, string ContractType, string Direction, long ProjectId, string ProjectCode,
    string ProjectName, long PartnerId, string PartnerName, string? PartnerTaxCode, DateOnly? SignedDate, DateOnly? EffectiveDate, DateOnly? ExpiryDate,
    string CurrencyCode, decimal OriginalValue, decimal ApprovedVariationValue, decimal CurrentValue, decimal VatRate, decimal AdvancePercent,
    decimal RetentionPercent, int WarrantyMonths, string PricingType, long? BoqId, string? BoqNo, long? WorkPackageId, string? WorkPackageCode,
    long? RfqAwardId, string? RfqNo, long? TenderPackageId, string? TenderPackageCode, long? OwnerUserId, string? OwnerName, long? WorkflowInstanceId,
    string? Note, string Status, string RowVersion, DateTime CreatedAt, long? CreatedBy, decimal LedgerCommitted,
    IReadOnlyList<ContractLineDto> Lines, IReadOnlyList<PaymentTermDto> PaymentTerms, IReadOnlyList<GuaranteeDto> Guarantees,
    IReadOnlyList<VariationSummaryDto> Variations, IReadOnlyList<AppendixDto> Appendices, bool IsFramework = false, decimal? FrameworkCeiling = null,
    decimal FrameworkOrdered = 0, IReadOnlyList<ContractPriceItemDto>? PriceItems = null,
    /// <summary>V072: value accepted (approved) on a contract without BOQ lines.</summary>
    decimal LumpSumAccepted = 0)
{
    /// <summary>
    /// V098: adjustment lines from the award's quotation (discount / shipping / other) – OriginalValue includes them (excl. VAT), so
    /// OriginalValue × (1 + VatRate) equals the approved award total.
    /// </summary>
    public IReadOnlyList<AdjustmentLineDto> Adjustments { get; init; } = [];
}

/// <summary>
/// Price-list line of a framework supply contract in force today: the signed price or the latest approved price appendix already effective
/// (AppendixNo / PriceFrom). OrderedQuantity = on purchase orders that are not cancelled (drafts included).
/// </summary>
public sealed record ContractPriceItemDto(long Id, int LineNo, long MaterialId, string MaterialCode, string MaterialName, string UomCode, decimal UnitPrice,
    decimal VatRate, decimal? MaxQuantity, decimal OrderedQuantity, string? Note, string? AppendixNo, DateOnly? PriceFrom);
public sealed record ContractPriceItemInput(long MaterialId, decimal UnitPrice, decimal VatRate, decimal? MaxQuantity, string? Note);
public sealed record CleanPriceItem(long MaterialId, long UomId, decimal UnitPrice, decimal VatRate, decimal? MaxQuantity, string? Note);

public sealed record ContractLineInput(long BoqItemId, decimal Quantity, decimal UnitPrice);
public sealed record PaymentTermInput(string Description, string TermType, decimal? Percent, decimal? Amount, int? DueDays, DateOnly? PlannedDate);
public sealed record ContractInput(string ContractType, long ProjectId, long PartnerId, string ContractName, string? ContractNo, DateOnly? SignedDate,
    DateOnly? EffectiveDate, DateOnly? ExpiryDate, string CurrencyCode, decimal OriginalValue, decimal VatRate, decimal AdvancePercent, decimal RetentionPercent,
    int WarrantyMonths, string PricingType, long? BoqId, long? RfqAwardId, long? WorkPackageId, long? TenderPackageId, long? OwnerUserId, string? Note,
    IReadOnlyList<ContractLineInput>? Lines, IReadOnlyList<PaymentTermInput>? PaymentTerms, string? RowVersion = null, bool IsFramework = false,
    decimal? FrameworkCeiling = null, IReadOnlyList<ContractPriceItemInput>? PriceItems = null);
public sealed record ContractFromAwardInput(string? ContractName, string? ContractNo, DateOnly? SignedDate, DateOnly? EffectiveDate, DateOnly? ExpiryDate);
public sealed record ContractStatusInput(string Status, string? Reason);
public sealed record GuaranteeInput(string GuaranteeType, string IssuingBank, string GuaranteeNo, decimal Amount, DateOnly IssueDate, DateOnly ExpiryDate);

public sealed record VariationLineDto(long Id, long? BoqItemId, string? ItemNo, string Description, long? UomId, string? UomCode, decimal Quantity,
    decimal UnitPrice, decimal Amount);
public sealed record VariationDetail(long Id, long ContractId, string ContractNo, string ContractName, string Direction, long ProjectId, string VariationNo,
    string Title, string? Reason, string VariationType, decimal ProposedAmount, decimal? ApprovedAmount, int TimeImpactDays, long? AppendixId,
    long? WorkflowInstanceId, string Status, string RowVersion, DateTime CreatedAt, long? CreatedBy, IReadOnlyList<VariationLineDto> Lines);
public sealed record VariationLineInput(long? BoqItemId, string? Description, long? UomId, decimal Quantity, decimal UnitPrice);
public sealed record VariationInput(string Title, string VariationType, string? Reason, int TimeImpactDays, IReadOnlyList<VariationLineInput> Lines,
    string? RowVersion = null);

// persistence rows
public sealed record ContractHeadRow(long Id, long TenantId, long CompanyId, string ContractNo, string ContractType, string Direction, long ProjectId,
    long PartnerId, decimal OriginalValue, decimal ApprovedVariationValue, DateOnly? ExpiryDate, long? WorkPackageId, long? RfqAwardId, string Status,
    long? CreatedBy, bool IsFramework = false);
public sealed record ContractPartnerRef(long Id, string PartnerName, bool IsCustomer, bool IsInvestor, bool IsSupplier, bool IsSubcontractor, string Status);
public sealed record BoqItemRef(long Id, string ItemNo, string Description, long? UomId, decimal Quantity, decimal UnitPrice, long BoqId);
public sealed record ContractLineRow(long Id, long BoqItemId, decimal ContractQuantity, decimal VariationQuantity, decimal AcceptedQuantity, decimal UnitPrice = 0);
public sealed record VariationHeadRow(long Id, long TenantId, long CompanyId, long ContractId, long ProjectId, string VariationNo, string Title, decimal ProposedAmount,
    int TimeImpactDays, string Status, long? CreatedBy);
public sealed record VariationLineRow(long? BoqItemId, decimal Quantity, decimal Amount, decimal UnitPrice = 0);
public sealed record TenderRef(long Id, string Status, long? ProjectId, long InvestorPartnerId);
public sealed record CleanContractLine(long BoqItemId, decimal Quantity, decimal UnitPrice);
public sealed record CleanVariationLine(long? BoqItemId, string Description, long? UomId, decimal Quantity, decimal UnitPrice);

public interface IContractRepository
{
    Task<PagedResult<ContractListItem>> ListAsync(long tenantId, long companyId, ContractQuery q, ProjectScope scope, long userId);
    Task<ContractHeadRow?> GetHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false);
    Task<ContractHeadRow?> GetHeadByIdAsync(long tenantId, long id);
    Task<ContractDetail?> GetAsync(long tenantId, long id);
    Task<ContractPartnerRef?> PartnerAsync(long tenantId, long partnerId);
    Task<string?> ProjectStatusAsync(long tenantId, long companyId, long projectId);
    Task<long?> FindCurrencyIdAsync(string code);
    Task<BoqItemRef?> BoqItemAsync(long tenantId, long projectId, long boqItemId);
    Task<bool> BoqUsableAsync(long tenantId, long projectId, long boqId);
    Task<TenderRef?> TenderAsync(long tenantId, long companyId, long tenderPackageId);
    /// <summary>
    /// Links a new revenue contract as the project's investor contract when the project has none yet and the contract is signed with the project's
    /// investor (INVESTOR) or main contractor (MAIN_CONTRACTOR); the project's contract value is copied from it. Returns true when linked.
    /// </summary>
    Task<bool> LinkAsProjectInvestorContractAsync(long contractId, long userId);
    /// <summary>Copies the contract's current value to the project that uses it as investor contract (no-op otherwise).</summary>
    Task SyncProjectContractValueAsync(long contractId, long userId);
    /// <summary>Clears the project link of a cancelled contract (the project keeps its last contract value). Returns the project id, if any.</summary>
    Task<long?> UnlinkProjectInvestorContractAsync(long contractId, long userId);
    Task<bool> InternalUserAsync(long tenantId, long userId);
    Task<bool> ContractNoExistsAsync(long companyId, string contractNo, long? excludeId);
    Task<bool> AwardHasActiveContractAsync(long awardId, long? excludeId);
    Task<bool> AwardHasActivePoAsync(long awardId);
    Task<bool> WorkPackageHasActiveContractAsync(long workPackageId, long? excludeId);
    Task<string?> WorkPackageStatusAsync(long tenantId, long workPackageId);
    Task<long> InsertAsync(long tenantId, long companyId, string contractNo, string direction, ContractInput i, long currencyId, long userId);
    Task<bool> UpdateAsync(long id, string contractNo, ContractInput i, long currencyId, byte[] rowVersion, long userId);
    Task ReplaceLinesAsync(long tenantId, long contractId, IReadOnlyList<CleanContractLine> lines, long userId);
    Task ReplaceAdjustmentsAsync(long tenantId, long contractId, IReadOnlyList<AdjustmentLine> items, long userId);
    Task<IReadOnlyList<AdjustmentLine>> AdjustmentLinesAsync(long contractId);
    Task ReplacePaymentTermsAsync(long tenantId, long contractId, IReadOnlyList<PaymentTermInput> terms, long userId);
    Task ReplacePriceItemsAsync(long tenantId, long contractId, IReadOnlyList<CleanPriceItem> items, long userId);
    Task<MaterialRef?> MaterialAsync(long tenantId, long materialId);
    Task SetStatusAsync(long id, string status, long userId);
    Task SetWorkflowAsync(long id, long instanceId, long userId);
    Task<long> InsertGuaranteeAsync(long tenantId, long contractId, GuaranteeInput g, long userId);
    Task<IReadOnlyList<ContractLineRow>> LineRowsAsync(long contractId);
    Task SetWorkPackageContractAsync(long workPackageId, long contractId, long userId);
    // variations
    Task<VariationHeadRow?> GetVariationHeadAsync(long tenantId, long id);
    Task<VariationDetail?> GetVariationAsync(long tenantId, long id);
    Task<string> NextVariationNoAsync(long contractId);
    Task<long> InsertVariationAsync(long tenantId, ContractHeadRow c, string no, VariationInput i, decimal amount, long userId);
    Task<bool> UpdateVariationAsync(long id, VariationInput i, decimal amount, byte[] rowVersion, long userId);
    Task ReplaceVariationLinesAsync(long tenantId, long variationId, IReadOnlyList<CleanVariationLine> lines, long userId);
    Task<IReadOnlyList<VariationLineRow>> VariationLinesAsync(long variationId);
    Task SetVariationStatusAsync(long id, string status, long userId);
    Task SetVariationWorkflowAsync(long id, long instanceId, long userId);
    /// <summary>Applies an approved variation: contract value, line quantities, expiry, appendix. Returns the appendix id.</summary>
    Task<long> ApplyVariationAsync(long tenantId, VariationHeadRow v, IReadOnlyList<VariationLineRow> lines, long userId);
    Task<IReadOnlyList<long>> VariationIdsAsync(long contractId);
    Task<decimal> PendingVariationAmountAsync(long contractId, long? excludeId);
}

/// <summary>
/// Contracts (revenue: with the investor / main contractor; cost: subcontract, supply, service, equipment rental).
/// Approval (workflow CONTRACT) activates the contract and posts its value as a COMMITTED commitment in the project ledger.
/// Changes of value only happen through approved variations, each posted as its own ledger entry. Nothing is ever deleted.
/// </summary>
public sealed class ContractService(
    IContractRepository repo, IPurchaseOrderRepository pos, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit,
    INumberingService numbering, WorkflowService workflow, LedgerPoster ledger)
{
    public static readonly string[] PricingTypes = ["LUMP_SUM", "UNIT_PRICE", "COST_PLUS", "MIXED"];
    public static readonly string[] TermTypes = ["ADVANCE", "PROGRESS", "MILESTONE", "FINAL", "RETENTION_RELEASE"];
    public static readonly string[] GuaranteeTypes = ["BID", "PERFORMANCE", "ADVANCE", "WARRANTY"];

    public async Task<PagedResult<ContractListItem>> ListAsync(ContractQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Contract.View);
        if (q.Status is not null && !ContractStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (q.Direction is not null && q.Direction is not ("REVENUE" or "COST")) throw ValidationException.For("direction", "Chiều hợp đồng không hợp lệ.");
        if (q.ContractType is not null && !ContractTypes.All.Contains(q.ContractType)) throw ValidationException.For("contractType", "Loại hợp đồng không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Contract.View);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<ContractDetail> GetAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Contract.View);
        return (await repo.GetAsync(me.TenantId, head.Id))!;
    }

    public Task<ContractDetail> CreateAsync(ContractInput input) => CreateCoreAsync(input, []);

    /// <summary>Adjustment lines (V098) only come from an award's quotation – never from the request body.</summary>
    private async Task<ContractDetail> CreateCoreAsync(ContractInput input, IReadOnlyList<AdjustmentLine> adjustments)
    {
        await authz.EnsurePermissionAsync(Permissions.Contract.Manage);
        await authz.EnsureProjectAccessAsync(input.ProjectId, Permissions.Contract.Manage);
        var id = await db.InTransactionAsync(async () =>
        {
            var (clean, lines, terms, prices, currencyId) = await ValidateAsync(input, null, adjustments);
            var no = clean.ContractNo ?? await numbering.NextAsync("CONTRACT", "HD");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, no, ContractTypes.DirectionOf(clean.ContractType), clean, currencyId, me.UserId);
            await repo.ReplaceLinesAsync(me.TenantId, newId, lines, me.UserId);
            await repo.ReplaceAdjustmentsAsync(me.TenantId, newId, adjustments, me.UserId);
            await repo.ReplacePaymentTermsAsync(me.TenantId, newId, terms, me.UserId);
            await repo.ReplacePriceItemsAsync(me.TenantId, newId, prices, me.UserId);
            await audit.WriteAsync("CREATE", "ctr.Contract", newId, null, new { clean, lines, adjustments, terms, prices });
            if (ContractTypes.Revenue.Contains(clean.ContractType) && await repo.LinkAsProjectInvestorContractAsync(newId, me.UserId))
                await audit.WriteAsync("LINK_INVESTOR_CONTRACT", "prj.Project", clean.ProjectId, null, new { InvestorContractId = newId, auto = true });
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>
    /// Draft contract from an approved RFQ award: subcontract (work package), supply (materials) or service. Lines tied to BOQ items are carried over
    /// at the awarded unit prices; otherwise the contract is lump-sum at the awarded value (excl. VAT). V098: the quotation's discount / shipping /
    /// other costs become adjustment lines (VAT-inclusive as quoted → excl. VAT at the contract's rate), so value × (1 + VAT) = award total.
    /// </summary>
    public async Task<ContractDetail> CreateFromAwardAsync(long awardId, ContractFromAwardInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Contract.Manage);
        var award = await pos.AwardAsync(me.TenantId, me.CompanyId, awardId) ?? throw new NotFoundException("Kết quả chọn thầu", awardId);
        await authz.EnsureProjectAccessAsync(award.ProjectId, Permissions.Contract.Manage);
        if (award.Status != "APPROVED") throw new BusinessRuleException("AWARD_NOT_APPROVED", "Kết quả chọn nhà cung cấp chưa được phê duyệt.");
        var lines = await pos.AwardRemainingAsync(awardId, null);
        var type = award.RfqType switch { "SUBCONTRACT" => "SUBCONTRACT", "MATERIAL" => "SUPPLY", _ => "SERVICE" };
        var byBoq = lines.All(l => l.BoqItemId is not null) && lines.Select(l => l.BoqItemId).Distinct().Count() == lines.Count;
        var value = lines.Sum(l => Math.Round(l.Quantity * l.UnitPrice, 4));
        var vat = lines.Count == 0 ? 0 : lines.GroupBy(l => l.VatRate).OrderByDescending(g => g.Count()).First().Key;
        var quote = await pos.AwardQuoteAdjustmentsAsync(awardId);
        var adjustments = quote is null ? [] : AwardAdjustments.Build(AwardAdjustments.Gross(quote), [(value, vat)], AwardAdjustments.Decimals(award.CurrencyCode),
            quote.QuotationId);
        if (!byBoq) value += adjustments.Sum(a => a.Amount); // lump sum: the value is the award's, adjustments included
        long? boqId = null;
        if (byBoq)
        {
            var boqs = new HashSet<long>();
            foreach (var l in lines)
                if (await repo.BoqItemAsync(me.TenantId, award.ProjectId, l.BoqItemId!.Value) is { } item) boqs.Add(item.BoqId);
            if (boqs.Count == 1) boqId = boqs.Single(); // lines spread over several BOQs keep the header BOQ empty
        }
        return await CreateCoreAsync(new ContractInput(type, award.ProjectId, award.PartnerId, input.ContractName ?? $"Hợp đồng theo {award.RfqNo}", input.ContractNo,
            input.SignedDate, input.EffectiveDate, input.ExpiryDate, award.CurrencyCode, value, vat, 0, 0, 0, byBoq ? "UNIT_PRICE" : "LUMP_SUM", boqId, award.Id,
            award.WorkPackageId, null, null, null,
            byBoq ? lines.Select(l => new ContractLineInput(l.BoqItemId!.Value, l.Quantity, l.UnitPrice)).ToList() : [],
            [new PaymentTermInput("Thanh toán theo khối lượng nghiệm thu", "PROGRESS", 100, null, 30, null)]), adjustments);
    }

    public async Task<ContractDetail> UpdateAsync(long id, ContractInput input)
    {
        var head = await HeadAsync(id, Permissions.Contract.Manage);
        if (head.Status != ContractStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa hợp đồng ở trạng thái Nháp.");
        if (input.ProjectId != head.ProjectId || input.ContractType != head.ContractType || input.RfqAwardId != head.RfqAwardId)
            throw ValidationException.For("contractType", "Không đổi dự án, loại hợp đồng hoặc kết quả chọn thầu của hợp đồng.");
        if (input.IsFramework != head.IsFramework) throw ValidationException.For("isFramework", "Không đổi hình thức hợp đồng nguyên tắc / hợp đồng thường sau khi lập.");
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            // V098: the award's adjustment lines stay; their value excl. VAT follows the contract's (possibly edited) VAT rate
            var stored = await repo.AdjustmentLinesAsync(id);
            var adjustments = stored.Count == 0 ? stored : AwardAdjustments.Build(stored.Select(a => (a.AdjustmentType, a.GrossAmount)).ToList(),
                [(1m, input.VatRate)], AwardAdjustments.Decimals(input.CurrencyCode?.ToUpperInvariant()), stored[0].QuotationId);
            var (clean, lines, terms, prices, currencyId) = await ValidateAsync(input, id, adjustments);
            if (!await repo.UpdateAsync(id, clean.ContractNo ?? head.ContractNo, clean, currencyId, rv, me.UserId))
                throw new ConflictException("Hợp đồng đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceLinesAsync(me.TenantId, id, lines, me.UserId);
            if (stored.Count > 0) await repo.ReplaceAdjustmentsAsync(me.TenantId, id, adjustments, me.UserId);
            await repo.ReplacePaymentTermsAsync(me.TenantId, id, terms, me.UserId);
            await repo.ReplacePriceItemsAsync(me.TenantId, id, prices, me.UserId);
            await audit.WriteAsync("UPDATE", "ctr.Contract", id, null, new { clean, lines, terms, prices });
            await repo.SyncProjectContractValueAsync(id, me.UserId);
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<ContractDetail> SubmitAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Contract.Manage);
        if (head.Status != ContractStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ trình hợp đồng ở trạng thái Nháp.");
        var detail = (await repo.GetAsync(me.TenantId, id))!;
        if (detail.IsFramework)
        {
            if (detail.PriceItems is not { Count: > 0 }) throw new BusinessRuleException("FRAMEWORK_NO_PRICES", "Hợp đồng nguyên tắc chưa có bảng giá.");
        }
        else if (detail.OriginalValue <= 0) throw new BusinessRuleException("CONTRACT_NO_VALUE", "Hợp đồng chưa có giá trị.");
        if (detail.SignedDate is null) throw ValidationException.For("signedDate", "Nhập ngày ký trước khi trình duyệt.");
        await db.InTransactionAsync(async () =>
        {
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.Contract, id, head.ContractNo,
                $"{(detail.IsFramework ? "Hợp đồng nguyên tắc" : "Hợp đồng")} {head.ContractNo} – {detail.PartnerName}",
                detail.IsFramework ? detail.FrameworkCeiling ?? 0 : detail.OriginalValue, head.ProjectId, null));
            await repo.SetWorkflowAsync(id, instanceId, me.UserId);
            await audit.WriteAsync("SUBMIT", "ctr.Contract", id, new { head.Status }, new { Status = ContractStatus.PendingApproval, instanceId });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>
    /// Manual transitions after activation. Draft → CANCELLED. Termination needs ctr.contract.approve and a reason; the remaining commitment
    /// (contract + approved variations) is reversed in the ledger.
    /// </summary>
    public async Task<ContractDetail> ChangeStatusAsync(long id, ContractStatusInput input)
    {
        var to = input.Status ?? "";
        var head = await HeadAsync(id, to == ContractStatus.Terminated ? Permissions.Contract.Approve : Permissions.Contract.Manage);
        var reason = AdminService.Optional(input.Reason, "reason", 1000);
        var allowed = head.Status == ContractStatus.Draft ? to == ContractStatus.Cancelled : ContractStatus.CanTransition(head.Status, to);
        if (!allowed) throw new BusinessRuleException("INVALID_TRANSITION", "Không thể chuyển hợp đồng sang trạng thái này.");
        if (to is ContractStatus.Terminated or ContractStatus.Suspended or ContractStatus.Cancelled && reason is null)
            throw ValidationException.For("reason", "Vui lòng nhập lý do.");
        await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.GetHeadAsync(me.TenantId, me.CompanyId, id, forUpdate: true))!;
            if (locked.Status != head.Status) throw new ConflictException("Hợp đồng vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            var reversed = 0;
            if (to == ContractStatus.Terminated)
            {
                if ((await repo.GetAsync(me.TenantId, id))!.Variations.Any(v => v.Status == "PENDING_APPROVAL"))
                    throw new BusinessRuleException("VARIATION_PENDING", "Còn phát sinh đang chờ duyệt – xử lý trước khi chấm dứt hợp đồng.");
                if ((await repo.LineRowsAsync(id)).Any(l => l.AcceptedQuantity > 0) || (await repo.GetAsync(me.TenantId, id))!.LumpSumAccepted > 0)
                    throw new BusinessRuleException("CONTRACT_HAS_ACCEPTANCE", "Hợp đồng đã có khối lượng nghiệm thu – thực hiện thanh lý thay vì chấm dứt.");
                reversed += await ledger.ReverseAsync(head.CompanyId, Ledger.SourceContract, id, $"Chấm dứt hợp đồng {head.ContractNo}: {reason}");
                foreach (var vid in await repo.VariationIdsAsync(id))
                    reversed += await ledger.ReverseAsync(head.CompanyId, Ledger.SourceVariation, vid, $"Chấm dứt hợp đồng {head.ContractNo}: {reason}");
            }
            await repo.SetStatusAsync(id, to, me.UserId);
            await audit.WriteAsync("STATUS", "ctr.Contract", id, new { head.Status }, new { Status = to, reason, reversedEntries = reversed });
            if (to == ContractStatus.Cancelled && await repo.UnlinkProjectInvestorContractAsync(id, me.UserId) is { } unlinkedProject)
                await audit.WriteAsync("UNLINK_INVESTOR_CONTRACT", "prj.Project", unlinkedProject, new { InvestorContractId = id }, new { InvestorContractId = (long?)null, reason });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<ContractDetail> AddGuaranteeAsync(long id, GuaranteeInput input)
    {
        var head = await HeadAsync(id, Permissions.Contract.Manage);
        if (head.Status is ContractStatus.Cancelled or ContractStatus.Liquidated) throw new BusinessRuleException("INVALID_STATUS", "Hợp đồng đã kết thúc.");
        if (!GuaranteeTypes.Contains(input.GuaranteeType)) throw ValidationException.For("guaranteeType", "Loại bảo lãnh không hợp lệ.");
        if (input.Amount <= 0) throw ValidationException.For("amount", "Giá trị bảo lãnh phải > 0.");
        if (input.ExpiryDate < input.IssueDate) throw ValidationException.For("expiryDate", "Ngày hết hạn phải sau ngày phát hành.");
        var clean = input with
        {
            IssuingBank = AdminService.Required(input.IssuingBank, "issuingBank", 150), GuaranteeNo = AdminService.Required(input.GuaranteeNo, "guaranteeNo", 100),
        };
        await db.InTransactionAsync(async () =>
        {
            var gid = await repo.InsertGuaranteeAsync(me.TenantId, id, clean, me.UserId);
            await audit.WriteAsync("ADD_GUARANTEE", "ctr.Contract", id, null, new { gid, clean });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    // ------------------------------------------------------------ variations
    public async Task<VariationDetail> GetVariationAsync(long variationId)
    {
        var v = await repo.GetVariationHeadAsync(me.TenantId, variationId) ?? throw new NotFoundException("Phát sinh", variationId);
        await HeadAsync(v.ContractId, Permissions.Contract.View);
        return (await repo.GetVariationAsync(me.TenantId, variationId))!;
    }

    public async Task<VariationDetail> CreateVariationAsync(long contractId, VariationInput input)
    {
        var head = await HeadAsync(contractId, Permissions.Contract.Manage);
        if (head.Status != ContractStatus.Active) throw new BusinessRuleException("CONTRACT_NOT_ACTIVE", "Chỉ lập phát sinh cho hợp đồng đang hiệu lực.");
        if (head.IsFramework)
            throw new BusinessRuleException("FRAMEWORK_NO_VARIATION", "Hợp đồng nguyên tắc không có giá trị riêng – khối lượng phát sinh đặt bằng đơn hàng theo bảng giá.");
        var id = await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.GetHeadAsync(me.TenantId, me.CompanyId, contractId, forUpdate: true))!;
            var (clean, lines, amount) = await ValidateVariationAsync(locked, input, null);
            var no = await repo.NextVariationNoAsync(contractId);
            var vid = await repo.InsertVariationAsync(me.TenantId, locked, no, clean, amount, me.UserId);
            await repo.ReplaceVariationLinesAsync(me.TenantId, vid, lines, me.UserId);
            await audit.WriteAsync("CREATE", "ctr.Variation", vid, null, new { contractId, clean, lines, amount });
            return vid;
        });
        return (await repo.GetVariationAsync(me.TenantId, id))!;
    }

    public async Task<VariationDetail> UpdateVariationAsync(long variationId, VariationInput input)
    {
        var v = await EditableVariationAsync(variationId);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var c = (await repo.GetHeadAsync(me.TenantId, me.CompanyId, v.ContractId, forUpdate: true))!;
            var (clean, lines, amount) = await ValidateVariationAsync(c, input, variationId);
            if (!await repo.UpdateVariationAsync(variationId, clean, amount, rv, me.UserId))
                throw new ConflictException("Phát sinh đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceVariationLinesAsync(me.TenantId, variationId, lines, me.UserId);
            await audit.WriteAsync("UPDATE", "ctr.Variation", variationId, null, new { clean, lines, amount });
        });
        return (await repo.GetVariationAsync(me.TenantId, variationId))!;
    }

    public async Task<VariationDetail> SubmitVariationAsync(long variationId)
    {
        var v = await EditableVariationAsync(variationId);
        var c = (await repo.GetHeadAsync(me.TenantId, me.CompanyId, v.ContractId))!;
        if (c.Status != ContractStatus.Active) throw new BusinessRuleException("CONTRACT_NOT_ACTIVE", "Hợp đồng không còn hiệu lực.");
        await EnsureContractPricesAsync(repo, c.Id, await repo.VariationLinesAsync(variationId));
        await db.InTransactionAsync(async () =>
        {
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.Variation, variationId, $"{c.ContractNo}/{v.VariationNo}",
                $"Phát sinh {v.VariationNo} – HĐ {c.ContractNo}: {v.Title}", Math.Abs(v.ProposedAmount), c.ProjectId, null));
            await repo.SetVariationWorkflowAsync(variationId, instanceId, me.UserId);
            await audit.WriteAsync("SUBMIT", "ctr.Variation", variationId, new { v.Status }, new { Status = "PENDING_APPROVAL", instanceId });
        });
        return (await repo.GetVariationAsync(me.TenantId, variationId))!;
    }

    public async Task<VariationDetail> CancelVariationAsync(long variationId)
    {
        var v = await EditableVariationAsync(variationId);
        await db.InTransactionAsync(async () =>
        {
            await repo.SetVariationStatusAsync(variationId, "CANCELLED", me.UserId);
            await audit.WriteAsync("CANCEL", "ctr.Variation", variationId, new { v.Status }, new { Status = "CANCELLED" });
        });
        return (await repo.GetVariationAsync(me.TenantId, variationId))!;
    }

    // ------------------------------------------------------------ helpers
    private async Task<ContractHeadRow> HeadAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var head = await repo.GetHeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Hợp đồng", id);
        await authz.EnsureProjectAccessAsync(head.ProjectId, permission);
        return head;
    }

    private async Task<VariationHeadRow> EditableVariationAsync(long variationId)
    {
        var v = await repo.GetVariationHeadAsync(me.TenantId, variationId) ?? throw new NotFoundException("Phát sinh", variationId);
        await HeadAsync(v.ContractId, Permissions.Contract.Manage);
        if (v.Status != "DRAFT") throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa/trình/hủy phát sinh ở trạng thái Nháp.");
        return v;
    }

    private async Task<(VariationInput, IReadOnlyList<CleanVariationLine>, decimal)> ValidateVariationAsync(ContractHeadRow c, VariationInput i, long? excludeId)
    {
        if (i.VariationType is not ("ADDITION" or "OMISSION" or "SUBSTITUTION")) throw ValidationException.For("variationType", "Loại phát sinh không hợp lệ.");
        if (i.TimeImpactDays is < -3650 or > 3650) throw ValidationException.For("timeImpactDays", "Ảnh hưởng tiến độ không hợp lệ.");
        if (i.Lines is null || i.Lines.Count == 0) throw ValidationException.For("lines", "Cần ít nhất một dòng phát sinh.");
        var contractLines = await repo.LineRowsAsync(c.Id);
        var lines = new List<CleanVariationLine>();
        for (var n = 0; n < i.Lines.Count; n++)
        {
            var l = i.Lines[n];
            if (l.Quantity == 0) throw ValidationException.For($"lines[{n}].quantity", "Khối lượng phát sinh khác 0 (âm = cắt giảm).");
            if (l.UnitPrice < 0) throw ValidationException.For($"lines[{n}].unitPrice", "Đơn giá không được âm.");
            var desc = AdminService.Optional(l.Description, $"lines[{n}].description", 1000);
            long? uom = l.UomId;
            if (l.BoqItemId is { } bid)
            {
                if (i.Lines.Count(x => x.BoqItemId == bid) > 1) throw ValidationException.For($"lines[{n}].boqItemId", "Mỗi hạng mục chỉ xuất hiện một lần trong phát sinh.");
                var cl = contractLines.FirstOrDefault(x => x.BoqItemId == bid);
                if (cl is null)
                {
                    // a new item of a contract with a bill of quantities: it must be an item of the project's approved BOQ, so that on approval it becomes
                    // a contract line that can be accepted, paid and settled
                    if (contractLines.Count == 0)
                        throw ValidationException.For($"lines[{n}].boqItemId", "Hợp đồng trọn gói không có bảng khối lượng – phát sinh hạng mục mới thì bỏ trống hạng mục.");
                    var newItem = await repo.BoqItemAsync(me.TenantId, c.ProjectId, bid)
                                  ?? throw ValidationException.For($"lines[{n}].boqItemId", "Hạng mục phải thuộc BOQ đã duyệt của dự án.");
                    if (l.Quantity < 0) throw ValidationException.For($"lines[{n}].quantity", "Hạng mục chưa có trong hợp đồng – không thể cắt giảm.");
                    desc ??= newItem.Description;
                    uom ??= newItem.UomId;
                }
                else
                {
                    EnsureContractPrice(cl, l.UnitPrice, n);
                    var after = cl.ContractQuantity + cl.VariationQuantity + l.Quantity;
                    if (after < 0 || after < cl.AcceptedQuantity)
                        throw new BusinessRuleException("VARIATION_BELOW_ACCEPTED", $"Dòng {n + 1}: khối lượng sau phát sinh nhỏ hơn khối lượng hợp đồng/đã nghiệm thu.");
                    var item = await repo.BoqItemAsync(me.TenantId, c.ProjectId, bid);
                    desc ??= item?.Description;
                    uom ??= item?.UomId;
                }
            }
            else if (contractLines.Count > 0)
                throw new BusinessRuleException("VARIATION_NEEDS_BOQ_ITEM",
                    $"Dòng {n + 1}: hợp đồng có bảng khối lượng – hạng mục phát sinh phải chọn hạng mục trong BOQ đã duyệt của dự án để nghiệm thu và thanh toán được.");
            if (desc is null) throw ValidationException.For($"lines[{n}].description", "Nhập nội dung hạng mục phát sinh.");
            lines.Add(new CleanVariationLine(l.BoqItemId, desc, uom, l.Quantity, l.UnitPrice));
        }
        var amount = lines.Sum(l => Math.Round(l.Quantity * l.UnitPrice, 4));
        if (i.VariationType == "ADDITION" && amount <= 0) throw ValidationException.For("variationType", "Phát sinh tăng phải có giá trị dương.");
        if (i.VariationType == "OMISSION" && amount >= 0) throw ValidationException.For("variationType", "Phát sinh giảm phải có giá trị âm.");
        var pending = await repo.PendingVariationAmountAsync(c.Id, excludeId);
        if (c.OriginalValue + c.ApprovedVariationValue + Math.Min(pending, 0) + amount < 0)
            throw new BusinessRuleException("CONTRACT_VALUE_NEGATIVE", "Giá trị hợp đồng sau phát sinh không được âm.");
        var clean = i with { Title = AdminService.Required(i.Title, "title"), Reason = AdminService.Optional(i.Reason, "reason", 4000) };
        return (clean, lines, amount);
    }

    /// <summary>
    /// A variation on an item already on the contract only changes the item's quantity: on approval the quantity is added to the contract line, which
    /// keeps its contract unit price. The variation is therefore valued at that price, so that Σ (contract + variation quantity) × unit price of the
    /// lines stays equal to the current contract value. A new price is a new item of the approved BOQ (see message).
    /// </summary>
    /// <summary>Re-checks the prices of a saved variation against the contract as it is now (submit, approval).</summary>
    internal static async Task EnsureContractPricesAsync(IContractRepository repo, long contractId, IReadOnlyList<VariationLineRow> lines)
    {
        var contractLines = await repo.LineRowsAsync(contractId);
        for (var n = 0; n < lines.Count; n++)
            if (lines[n].BoqItemId is { } bid && contractLines.FirstOrDefault(x => x.BoqItemId == bid) is { } cl)
                EnsureContractPrice(cl, lines[n].UnitPrice, n);
    }

    internal static void EnsureContractPrice(ContractLineRow line, decimal unitPrice, int index)
    {
        if (Math.Round(unitPrice, 4) == Math.Round(line.UnitPrice, 4)) return;
        throw new BusinessRuleException("VARIATION_PRICE_MISMATCH",
            $"Dòng {index + 1}: hạng mục đã có trong hợp đồng với đơn giá {line.UnitPrice:#,##0.####} – phát sinh khối lượng của hạng mục này phải dùng đúng đơn giá hợp đồng "
            + $"(đang nhập {unitPrice:#,##0.####}). Nếu phần khối lượng phát sinh áp đơn giá mới đã thỏa thuận, hãy đưa nó vào BOQ đã duyệt của dự án thành hạng mục riêng "
            + "(BOQ phát sinh hoặc phiên bản dự toán mới ở Dự toán công trình) rồi chọn hạng mục đó trong phát sinh – khi duyệt, hạng mục mới thành dòng hợp đồng với đơn giá của nó.");
    }

    private async Task<(ContractInput, IReadOnlyList<CleanContractLine>, IReadOnlyList<PaymentTermInput>, IReadOnlyList<CleanPriceItem>, long)> ValidateAsync(
        ContractInput i, long? id, IReadOnlyList<AdjustmentLine> adjustments)
    {
        var prices = new List<CleanPriceItem>();
        if (i.IsFramework)
        {
            // a framework contract is a price list: no value of its own, no BOQ lines; purchase orders placed against it are the commitments
            if (i.ContractType != "SUPPLY") throw ValidationException.For("isFramework", "Chỉ hợp đồng cung cấp vật tư được lập dạng hợp đồng nguyên tắc.");
            if (i.RfqAwardId is not null || i.WorkPackageId is not null || i.TenderPackageId is not null)
                throw ValidationException.For("isFramework", "Hợp đồng nguyên tắc không gắn kết quả chọn thầu, gói thầu phụ hoặc gói thầu.");
            if (i.Lines is { Count: > 0 }) throw ValidationException.For("lines", "Hợp đồng nguyên tắc dùng bảng giá vật tư, không dùng dòng khối lượng BOQ.");
            if (i.FrameworkCeiling is <= 0) throw ValidationException.For("frameworkCeiling", "Hạn mức giá trị phải > 0 (bỏ trống nếu không giới hạn).");
            if (i.PriceItems is null || i.PriceItems.Count == 0) throw ValidationException.For("priceItems", "Cần ít nhất một dòng bảng giá.");
            if (i.PriceItems.Count > 500) throw ValidationException.For("priceItems", "Tối đa 500 dòng bảng giá.");
            for (var n = 0; n < i.PriceItems.Count; n++)
            {
                var pi = i.PriceItems[n];
                if (pi.UnitPrice < 0) throw ValidationException.For($"priceItems[{n}].unitPrice", "Đơn giá không được âm.");
                if (pi.VatRate is < 0 or > 100) throw ValidationException.For($"priceItems[{n}].vatRate", "Thuế suất từ 0 đến 100%.");
                if (pi.MaxQuantity is <= 0) throw ValidationException.For($"priceItems[{n}].maxQuantity", "Khối lượng tối đa phải > 0 (bỏ trống nếu không giới hạn).");
                var m = await repo.MaterialAsync(me.TenantId, pi.MaterialId) ?? throw ValidationException.For($"priceItems[{n}].materialId", "Vật tư không tồn tại.");
                if (m.Status != MaterialStatus.Active) throw ValidationException.For($"priceItems[{n}].materialId", $"Vật tư '{m.Name}' chưa được kích hoạt.");
                prices.Add(new CleanPriceItem(m.Id, m.BaseUomId, pi.UnitPrice, pi.VatRate, pi.MaxQuantity, AdminService.Optional(pi.Note, $"priceItems[{n}].note", 500)));
            }
            if (prices.Select(x => x.MaterialId).Distinct().Count() != prices.Count) throw ValidationException.For("priceItems", "Mỗi vật tư chỉ có một đơn giá trong bảng giá.");
            i = i with { PricingType = "UNIT_PRICE", OriginalValue = 0, BoqId = null };
        }
        else if (i.PriceItems is { Count: > 0 } || i.FrameworkCeiling is not null)
            throw ValidationException.For("priceItems", "Bảng giá và hạn mức chỉ dùng cho hợp đồng nguyên tắc.");
        if (!ContractTypes.All.Contains(i.ContractType)) throw ValidationException.For("contractType", "Loại hợp đồng không hợp lệ.");
        if (!PricingTypes.Contains(i.PricingType)) throw ValidationException.For("pricingType", "Hình thức giá không hợp lệ.");
        var projectStatus = await repo.ProjectStatusAsync(me.TenantId, me.CompanyId, i.ProjectId) ?? throw new NotFoundException("Dự án", i.ProjectId);
        if (projectStatus is not (ProjectStatus.Planning or ProjectStatus.Active)) throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án không ở trạng thái cho phép ký hợp đồng.");
        var partner = await repo.PartnerAsync(me.TenantId, i.PartnerId) ?? throw ValidationException.For("partnerId", "Đối tác không tồn tại.");
        var roleOk = i.ContractType switch
        {
            "INVESTOR" or "MAIN_CONTRACTOR" => partner.IsInvestor || partner.IsCustomer,
            "SUBCONTRACT" => partner.IsSubcontractor,
            "SUPPLY" => partner.IsSupplier,
            _ => partner.IsSupplier || partner.IsSubcontractor,
        };
        if (!roleOk || partner.Status != "ACTIVE") throw ValidationException.For("partnerId", $"'{partner.PartnerName}' không phù hợp với loại hợp đồng hoặc không hoạt động.");
        var currencyId = await repo.FindCurrencyIdAsync((i.CurrencyCode ?? "").ToUpperInvariant()) ?? throw ValidationException.For("currencyCode", "Tiền tệ không hợp lệ.");
        if (i.EffectiveDate is { } ef && i.ExpiryDate is { } ex && ex < ef) throw ValidationException.For("expiryDate", "Ngày hết hạn phải sau ngày hiệu lực.");
        if (i.VatRate is < 0 or > 100) throw ValidationException.For("vatRate", "Thuế suất từ 0 đến 100%.");
        if (i.AdvancePercent is < 0 or > 100) throw ValidationException.For("advancePercent", "Tạm ứng từ 0 đến 100%.");
        if (i.RetentionPercent is < 0 or > 100) throw ValidationException.For("retentionPercent", "Giữ lại từ 0 đến 100%.");
        if (i.WarrantyMonths is < 0 or > 600) throw ValidationException.For("warrantyMonths", "Thời gian bảo hành không hợp lệ.");
        if (i.OriginalValue < 0) throw ValidationException.For("originalValue", "Giá trị hợp đồng không được âm.");
        var no = AdminService.Optional(i.ContractNo, "contractNo", 50);
        if (no is not null && await repo.ContractNoExistsAsync(me.CompanyId, no, id)) throw new ConflictException($"Số hợp đồng '{no}' đã tồn tại.", "DUPLICATE_CONTRACT_NO");
        if (i.BoqId is { } boq && !await repo.BoqUsableAsync(me.TenantId, i.ProjectId, boq)) throw ValidationException.For("boqId", "BOQ phải là BOQ đã duyệt của dự án.");
        if (i.OwnerUserId is { } owner && !await repo.InternalUserAsync(me.TenantId, owner)) throw ValidationException.For("ownerUserId", "Người phụ trách không hợp lệ.");
        var isRevenue = ContractTypes.Revenue.Contains(i.ContractType);
        if (i.TenderPackageId is { } tp)
        {
            if (!isRevenue) throw ValidationException.For("tenderPackageId", "Chỉ hợp đồng doanh thu gắn với gói thầu đã trúng.");
            var tender = await repo.TenderAsync(me.TenantId, me.CompanyId, tp) ?? throw ValidationException.For("tenderPackageId", "Gói thầu không tồn tại.");
            if (tender.Status != TenderStatus.Won) throw new BusinessRuleException("TENDER_NOT_WON", "Gói thầu chưa có kết quả trúng thầu.");
            if (tender.ProjectId is { } tpProject && tpProject != i.ProjectId)
                throw ValidationException.For("projectId", "Gói thầu đã gắn với dự án khác – hợp đồng phải thuộc dự án của gói thầu.");
            if (tender.InvestorPartnerId != i.PartnerId)
                throw ValidationException.For("partnerId", "Bên ký hợp đồng phải là bên mời thầu của gói thầu đã trúng.");
        }
        if (i.RfqAwardId is { } awardId)
        {
            if (isRevenue) throw ValidationException.For("rfqAwardId", "Hợp đồng doanh thu không lập từ kết quả chọn nhà cung cấp.");
            var award = await pos.AwardAsync(me.TenantId, me.CompanyId, awardId, forUpdate: true) ?? throw ValidationException.For("rfqAwardId", "Kết quả chọn thầu không tồn tại.");
            if (award.Status != "APPROVED") throw new BusinessRuleException("AWARD_NOT_APPROVED", "Kết quả chọn nhà cung cấp chưa được phê duyệt.");
            if (award.ProjectId != i.ProjectId || award.PartnerId != i.PartnerId) throw ValidationException.For("rfqAwardId", "Hợp đồng phải cùng dự án và đối tác với kết quả chọn thầu.");
            if (await repo.AwardHasActiveContractAsync(awardId, id)) throw new ConflictException("Kết quả chọn thầu này đã có hợp đồng.", "AWARD_HAS_CONTRACT");
            if (await repo.AwardHasActivePoAsync(awardId)) throw new BusinessRuleException("AWARD_HAS_PO", "Kết quả chọn thầu đã được đặt hàng bằng đơn mua hàng – không lập thêm hợp đồng (tránh cam kết trùng).");
            if (award.WorkPackageId is { } awp && i.WorkPackageId != awp) throw ValidationException.For("workPackageId", "Hợp đồng thầu phụ phải gắn gói thầu phụ của phiên báo giá.");
        }
        if (i.WorkPackageId is { } wp)
        {
            if (i.ContractType != "SUBCONTRACT") throw ValidationException.For("workPackageId", "Chỉ hợp đồng thầu phụ gắn gói thầu phụ.");
            if (await repo.WorkPackageHasActiveContractAsync(wp, id)) throw new ConflictException("Gói thầu phụ đã có hợp đồng.", "PACKAGE_HAS_CONTRACT");
            if (await repo.WorkPackageStatusAsync(me.TenantId, wp) == "CANCELLED")
                throw new BusinessRuleException("PACKAGE_CANCELLED", "Gói thầu phụ đã hủy – không lập hợp đồng cho gói này.");
        }

        var lines = new List<CleanContractLine>();
        foreach (var (l, n) in (i.Lines ?? []).Select((l, n) => (l, n)))
        {
            if (l.Quantity < 0 || l.UnitPrice < 0) throw ValidationException.For($"lines[{n}].quantity", "Khối lượng và đơn giá không được âm.");
            if (await repo.BoqItemAsync(me.TenantId, i.ProjectId, l.BoqItemId) is null)
                throw ValidationException.For($"lines[{n}].boqItemId", "Hạng mục phải thuộc BOQ đã duyệt của dự án.");
            lines.Add(new CleanContractLine(l.BoqItemId, l.Quantity, l.UnitPrice));
        }
        if (lines.Select(l => l.BoqItemId).Distinct().Count() != lines.Count) throw ValidationException.For("lines", "Mỗi hạng mục BOQ chỉ xuất hiện một lần.");
        // V098: a unit-price contract is worth its lines plus the award's adjustment lines (a lump sum is worth what was entered)
        var value = i.PricingType == "UNIT_PRICE" && lines.Count > 0
            ? lines.Sum(l => Math.Round(l.Quantity * l.UnitPrice, 4)) + adjustments.Sum(a => a.Amount)
            : i.OriginalValue;
        if (value < 0) throw ValidationException.For("originalValue", "Giá trị hợp đồng sau điều chỉnh không được âm.");

        var terms = new List<PaymentTermInput>();
        foreach (var (t, n) in (i.PaymentTerms ?? []).Select((t, n) => (t, n)))
        {
            if (!TermTypes.Contains(t.TermType)) throw ValidationException.For($"paymentTerms[{n}].termType", "Loại đợt thanh toán không hợp lệ.");
            if (t.Percent is null == t.Amount is null) throw ValidationException.For($"paymentTerms[{n}].percent", "Nhập tỷ lệ % hoặc số tiền (một trong hai).");
            if (t.Percent is < 0 or > 100) throw ValidationException.For($"paymentTerms[{n}].percent", "Tỷ lệ từ 0 đến 100%.");
            if (t.Amount is < 0) throw ValidationException.For($"paymentTerms[{n}].amount", "Số tiền không được âm.");
            if (t.DueDays is < 0 or > 3650) throw ValidationException.For($"paymentTerms[{n}].dueDays", "Thời hạn thanh toán không hợp lệ.");
            terms.Add(t with { Description = AdminService.Required(t.Description, $"paymentTerms[{n}].description", 500) });
        }
        if (terms.Sum(t => t.Percent ?? 0) > 100) throw ValidationException.For("paymentTerms", "Tổng tỷ lệ các đợt thanh toán vượt 100%.");
        if (terms.Sum(t => t.Amount ?? 0) > value) throw ValidationException.For("paymentTerms", "Tổng số tiền các đợt vượt giá trị hợp đồng.");

        var clean = i with
        {
            ContractNo = no, ContractName = AdminService.Required(i.ContractName, "contractName"), OriginalValue = value,
            Note = AdminService.Optional(i.Note, "note", 8000),
        };
        return (clean, lines, terms, prices, currencyId);
    }
}

/// <summary>CONTRACT approval: activates the contract and posts its value (COST or REVENUE, COMMITTED). Subcontract packages become CONTRACTED.</summary>
public sealed class ContractHandler(IContractRepository repo, LedgerPoster ledger, IAuditService audit, ICurrentUser me, IAuthorizationService authz,
    INotificationService notifications, Finance.ContractCostCodes costCodes) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.Contract;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var c = await repo.GetHeadByIdAsync(me.TenantId, documentId);
        if (c is null) return false;
        try { await authz.EnsureProjectAccessAsync(c.ProjectId, Permissions.Contract.View); return true; }
        catch (AppException) { return false; }
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var c = await repo.GetHeadByIdAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Hợp đồng", instance.DocumentId);
        var category = c.Direction == "REVENUE" ? Ledger.Revenue : Ledger.Cost;
        // a framework contract commits nothing by itself: each purchase order placed against it posts its own commitment
        if (!c.IsFramework)
            await ledger.PostAsync(c.TenantId, c.CompanyId,
                // BAD-027: the cost code shared by the contract's BOQ lines (none when they differ – the contract's split decides)
                [new LedgerPosting(c.ProjectId, category, Ledger.Committed, (await costCodes.ForContractAsync(c.Id)).Shared, c.PartnerId, c.OriginalValue,
                    Ledger.SourceContract, c.Id, 0, $"Hợp đồng {c.ContractNo}")]);
        await repo.SetStatusAsync(c.Id, ContractStatus.Active, me.UserId);
        if (c.WorkPackageId is { } wp) await repo.SetWorkPackageContractAsync(wp, c.Id, me.UserId);
        await audit.WriteAsync("APPROVE", "ctr.Contract", c.Id, new { c.Status }, new { Status = ContractStatus.Active, c.OriginalValue, WorkflowInstanceId = instance.Id });
        if (c.CreatedBy is { } creator)
            await notifications.NotifyAsync(me.TenantId, [creator], "CONTRACT", $"Hợp đồng {c.ContractNo} đã được duyệt", null, "ctr.Contract", c.Id);
    }

    public Task OnRejectedAsync(InstanceRow instance) => BackToDraftAsync(instance, "REJECTED");
    public Task OnReturnedAsync(InstanceRow instance) => BackToDraftAsync(instance, "RETURNED");
    public Task OnCancelledAsync(InstanceRow instance) => BackToDraftAsync(instance, "CANCELLED");

    private async Task BackToDraftAsync(InstanceRow instance, string outcome)
    {
        var c = await repo.GetHeadByIdAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Hợp đồng", instance.DocumentId);
        await repo.SetStatusAsync(c.Id, ContractStatus.Draft, me.UserId);
        await audit.WriteAsync("WORKFLOW_" + outcome, "ctr.Contract", c.Id, new { c.Status }, new { Status = ContractStatus.Draft, WorkflowInstanceId = instance.Id });
        if (outcome != "CANCELLED" && c.CreatedBy is { } creator)
            await notifications.NotifyAsync(me.TenantId, [creator], "CONTRACT", $"Hợp đồng {c.ContractNo} chưa được duyệt ({outcome})", null, "ctr.Contract", c.Id);
    }
}

/// <summary>VARIATION approval: contract value, quantities and expiry change, an appendix is recorded and the delta is posted to the ledger.</summary>
public sealed class VariationHandler(IContractRepository repo, LedgerPoster ledger, IAuditService audit, ICurrentUser me, IAuthorizationService authz,
    Finance.ContractCostCodes costCodes) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.Variation;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var v = await repo.GetVariationHeadAsync(me.TenantId, documentId);
        if (v is null) return false;
        try { await authz.EnsureProjectAccessAsync(v.ProjectId, Permissions.Contract.View); return true; }
        catch (AppException) { return false; }
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var v = await repo.GetVariationHeadAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Phát sinh", instance.DocumentId);
        var c = await repo.GetHeadAsync(v.TenantId, v.CompanyId, v.ContractId, forUpdate: true) ?? throw new NotFoundException("Hợp đồng", v.ContractId);
        if (c.Status != ContractStatus.Active) throw new BusinessRuleException("CONTRACT_NOT_ACTIVE", "Hợp đồng không còn hiệu lực – không thể duyệt phát sinh.");
        if (c.OriginalValue + c.ApprovedVariationValue + v.ProposedAmount < 0)
            throw new BusinessRuleException("CONTRACT_VALUE_NEGATIVE", "Giá trị hợp đồng sau phát sinh không được âm.");
        var lines = await repo.VariationLinesAsync(v.Id);
        // the contract may have changed since the draft (e.g. another variation turned the same BOQ item into a contract line at its own price)
        await ContractService.EnsureContractPricesAsync(repo, c.Id, lines);
        var appendixId = await repo.ApplyVariationAsync(me.TenantId, v, lines, me.UserId);
        await repo.SyncProjectContractValueAsync(c.Id, me.UserId);
        await ledger.PostAsync(c.TenantId, c.CompanyId,
            // BAD-027: the code shared by the contract's BOQ lines once the variation is applied
            [new LedgerPosting(c.ProjectId, c.Direction == "REVENUE" ? Ledger.Revenue : Ledger.Cost, Ledger.Committed, (await costCodes.ForContractAsync(c.Id)).Shared,
                c.PartnerId, v.ProposedAmount, Ledger.SourceVariation, v.Id, 0, $"Phát sinh {v.VariationNo} – HĐ {c.ContractNo}")]);
        await audit.WriteAsync("APPROVE", "ctr.Variation", v.Id, new { v.Status },
            new { Status = "APPROVED", v.ProposedAmount, appendixId, newValue = c.OriginalValue + c.ApprovedVariationValue + v.ProposedAmount, WorkflowInstanceId = instance.Id });
    }

    public Task OnRejectedAsync(InstanceRow instance) => SetAsync(instance, "REJECTED");
    public Task OnReturnedAsync(InstanceRow instance) => SetAsync(instance, "DRAFT");
    public Task OnCancelledAsync(InstanceRow instance) => SetAsync(instance, "DRAFT");

    private async Task SetAsync(InstanceRow instance, string status)
    {
        var v = await repo.GetVariationHeadAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Phát sinh", instance.DocumentId);
        await repo.SetVariationStatusAsync(v.Id, status, me.UserId);
        await audit.WriteAsync("WORKFLOW_" + status, "ctr.Variation", v.Id, new { v.Status }, new { Status = status, WorkflowInstanceId = instance.Id });
    }
}
