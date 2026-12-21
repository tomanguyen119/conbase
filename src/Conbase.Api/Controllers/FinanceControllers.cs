using Conbase.Application.Finance;
using Conbase.Application.Rfqs;
using Conbase.Shared;
using Microsoft.AspNetCore.Authorization;
using Conbase.Api.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Sec = Conbase.Application.Security;
using Microsoft.AspNetCore.RateLimiting;

namespace Conbase.Api.Controllers;

[Route("api/acceptances")]
public sealed class AcceptancesController(AcceptanceService svc, ContractSiteService contractSite) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<AcceptanceListItem>>>> List([FromQuery] AcceptanceQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<AcceptanceDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<AcceptanceDetail>>> Create(AcceptanceInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<AcceptanceDetail>>> Update(long id, AcceptanceInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/submit")] public async Task<ActionResult<ApiResponse<AcceptanceDetail>>> Submit(long id) => Ok(await svc.SubmitAsync(id));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<AcceptanceDetail>>> Cancel(long id) => Ok(await svc.CancelAsync(id));
    [HttpPost("{id:long}/revoke")] public async Task<ActionResult<ApiResponse<AcceptanceDetail>>> Revoke(long id, ReasonInput input) => Ok(await svc.RevokeAsync(id, input.Reason));
    // V102: per-project rule for acceptances past the verified site quantity (BLOCK | SECOND_APPROVER)
    [HttpGet("site-policy/{projectId:long}")] public async Task<ActionResult<ApiResponse<AcceptanceSitePolicyDto>>> SitePolicy(long projectId) => Ok(await svc.SitePolicyAsync(projectId));
    [HttpPut("site-policy/{projectId:long}")] public async Task<ActionResult<ApiResponse<AcceptanceSitePolicyDto>>> SaveSitePolicy(long projectId, AcceptanceSitePolicyInput input) => Ok(await svc.SaveSitePolicyAsync(projectId, input));
    // W2-05: lines proposed from the verified site quantity (read only – nothing is created) and progress / site / acceptance reconciliation per WBS (D4)
    [HttpGet("site-suggestion")] public async Task<ActionResult<ApiResponse<IReadOnlyList<AcceptanceSiteSuggestion>>>> SiteSuggestion([FromQuery] AcceptanceSiteSuggestionQuery q) => Ok(await svc.SiteSuggestionAsync(q));
    [HttpGet("progress-reconciliation/{projectId:long}")] public async Task<ActionResult<ApiResponse<ProgressReconciliation>>> ProgressReconciliation(long projectId) => Ok(await svc.ProgressReconciliationAsync(projectId));
    // D6-04 (BAD-P28): per subcontract line – contract quantity, site quantity verified for this contract, accepted / waiting, and the company cap rule
    [HttpGet("contract-site/{contractId:long}")] public async Task<ActionResult<ApiResponse<ContractSiteService.Overview>>> ContractSite(long contractId) => Ok(await contractSite.GetAsync(contractId));
}

[Route("api/contracts/{id:long}/reconciliation")]
public sealed class ContractReconciliationController(ReconciliationService svc) : ApiControllerBase
{
    /// <summary>Contract – acceptance – payment claim – invoice reconciliation (V045, read only).</summary>
    [HttpGet] public async Task<ActionResult<ApiResponse<ContractReconciliation>>> Get(long id) => Ok(await svc.GetAsync(id));
}

[Route("api/payment-claims")]
public sealed class PaymentClaimsController(ClaimService svc, ClaimDocumentService docs) : ApiControllerBase
{
    // document checklist (V045): every change returns the refreshed claim
    [HttpPost("{id:long}/documents/init")] public async Task<ActionResult<ApiResponse<ClaimDetail>>> InitDocuments(long id) { await docs.InitAsync(id); return Ok(await svc.GetAsync(id)); }
    [HttpPost("{id:long}/documents")] public async Task<ActionResult<ApiResponse<ClaimDetail>>> AddDocument(long id, ClaimDocumentNew input) { await docs.AddAsync(id, input); return Ok(await svc.GetAsync(id)); }
    [HttpPut("{id:long}/documents/{itemId:long}")] public async Task<ActionResult<ApiResponse<ClaimDetail>>> UpdateDocument(long id, long itemId, ClaimDocumentUpdate input) { await docs.UpdateAsync(id, itemId, input); return Ok(await svc.GetAsync(id)); }
    [HttpDelete("{id:long}/documents/{itemId:long}")] public async Task<ActionResult<ApiResponse<ClaimDetail>>> RemoveDocument(long id, long itemId) { await docs.DeleteAsync(id, itemId); return Ok(await svc.GetAsync(id)); }

    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<ClaimListItem>>>> List([FromQuery] ClaimQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<ClaimDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost("preview")] public async Task<ActionResult<ApiResponse<ClaimPreview>>> Preview(ClaimInput input) => Ok(await svc.PreviewAsync(input));
    [HttpPost] public async Task<ActionResult<ApiResponse<ClaimDetail>>> Create(ClaimInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<ClaimDetail>>> Update(long id, ClaimInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/submit")] public async Task<ActionResult<ApiResponse<ClaimDetail>>> Submit(long id) => Ok(await svc.SubmitAsync(id));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<ClaimDetail>>> Cancel(long id) => Ok(await svc.CancelAsync(id));
    [HttpPost("{id:long}/certify")] public async Task<ActionResult<ApiResponse<ClaimDetail>>> Certify(long id, CertifyInput input) => Ok(await svc.CertifyAsync(id, input));
    [HttpPost("{id:long}/investor-reject")] public async Task<ActionResult<ApiResponse<ClaimDetail>>> InvestorReject(long id, ReasonInput input) => Ok(await svc.InvestorRejectAsync(id, input.Reason));
}

[Route("api/contracts")]
public sealed class ContractFinanceController(SettlementService settlements, DebtService debts) : ApiControllerBase
{
    [HttpGet("{id:long}/settlement")] public async Task<ActionResult<ApiResponse<SettlementDetail?>>> Settlement(long id) => Ok(await settlements.GetByContractAsync(id));
    [HttpPost("{id:long}/settlement")] public async Task<ActionResult<ApiResponse<SettlementDetail>>> PrepareSettlement(long id, SettlementInput input) => Ok(await settlements.PrepareAsync(id, input));
    [HttpPost("{id:long}/advance")] public async Task<ActionResult<ApiResponse<object>>> Advance(long id, AdvanceInput input) => Created(await debts.CreateAdvanceAsync(id, input));
}

[Route("api/settlements")]
public sealed class SettlementsController(SettlementService svc, LiquidationService liquidation) : ApiControllerBase
{
    [HttpGet("{id:long}/liquidation")] public async Task<ActionResult<ApiResponse<LiquidationDto>>> Liquidation(long id) => Ok(await liquidation.GetAsync(id));
    [HttpPut("{id:long}/liquidation")] public async Task<ActionResult<ApiResponse<LiquidationDto>>> SaveLiquidation(long id, LiquidationInput input) =>
        Ok(await liquidation.UpdateAsync(id, input));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<SettlementDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost("{id:long}/submit")] public async Task<ActionResult<ApiResponse<SettlementDetail>>> Submit(long id) => Ok(await svc.SubmitAsync(id));
}

[Route("api/payables")]
public sealed class PayablesController(DebtService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<PayableListItem>>>> List([FromQuery] DebtQuery q) => Ok(await svc.ListPayablesAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<PayableDetail>>> Get(long id) => Ok(await svc.GetPayableAsync(id));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<PayableDetail>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelPayableAsync(id, input.Reason));
}

[Route("api/receivables")]
public sealed class ReceivablesController(DebtService svc, ReceiptVoucherService receipts) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<ReceivableListItem>>>> List([FromQuery] DebtQuery q) => Ok(await svc.ListReceivablesAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<ReceivableDetail>>> Get(long id) => Ok(await svc.GetReceivableAsync(id));
    /// <summary>Money received for this receivable only: recorded as a receipt voucher with one line.</summary>
    [HttpPost("{id:long}/receipts")]
    public async Task<ActionResult<ApiResponse<ReceivableDetail>>> Receipt(long id, ReceiptInput input)
    {
        await receipts.CreateForReceivableAsync(id, input);
        return Created(await svc.GetReceivableAsync(id));
    }
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<ReceivableDetail>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelReceivableAsync(id, input.Reason));
}

[Route("api/ap-invoices")]
public sealed class ApInvoicesController(DebtService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<ApInvoiceListItem>>>> List([FromQuery] ApInvoiceQuery q) => Ok(await svc.ListApInvoicesAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<ApInvoiceDetail>>> Get(long id) => Ok(await svc.GetApInvoiceAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<ApInvoiceDetail>>> Create(ApInvoiceInput input) => Created(await svc.CreateApInvoiceAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<ApInvoiceDetail>>> Update(long id, ApInvoiceInput input) => Ok(await svc.UpdateApInvoiceAsync(id, input));
    [HttpPost("{id:long}/post")] public async Task<ActionResult<ApiResponse<ApInvoiceDetail>>> Post(long id) => Ok(await svc.PostApInvoiceAsync(id));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<ApInvoiceDetail>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelApInvoiceAsync(id, input.Reason));
    [HttpPut("{id:long}/matches")] public async Task<ActionResult<ApiResponse<ApInvoiceDetail>>> Matches(long id, ApInvoiceMatchesInput input) => Ok(await svc.UpdateInvoiceMatchesAsync(id, input));
    [HttpGet("po-lines/{poId:long}")] public async Task<ActionResult<ApiResponse<IReadOnlyList<PoLineForInvoice>>>> PoLines(long poId, [FromQuery] long? invoiceId) =>
        Ok(await svc.PoLinesForInvoiceAsync(poId, invoiceId));
}

[Route("api/ar-invoices")]
public sealed class ArInvoicesController(ArInvoiceService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<ArInvoiceListItem>>>> List([FromQuery] ArInvoiceQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("summary")] public async Task<ActionResult<ApiResponse<ArInvoiceSummary>>> Summary([FromQuery] ArInvoiceQuery q) => Ok(await svc.SummaryAsync(q));
    [HttpGet("uninvoiced-claims")] public async Task<ActionResult<ApiResponse<IReadOnlyList<UninvoicedClaim>>>> Uninvoiced([FromQuery] long? projectId) =>
        Ok(await svc.UninvoicedClaimsAsync(projectId));
    [HttpGet("vat-register")] public async Task<ActionResult<ApiResponse<ArVatRegister>>> VatRegister([FromQuery] DateOnly? from, [FromQuery] DateOnly? to,
        [FromQuery] long? projectId) => Ok(await svc.VatRegisterAsync(from, to, projectId));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<ArInvoiceDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<ArInvoiceDetail>>> Create(ArInvoiceInput input) => Created(await svc.CreateAsync(input));
    [HttpPost("{id:long}/adjustments")] public async Task<ActionResult<ApiResponse<ArInvoiceDetail>>> Adjust(long id, ArInvoiceInput input) =>
        Created(await svc.CreateAdjustmentAsync(id, input));
    [HttpPost("{id:long}/replacements")] public async Task<ActionResult<ApiResponse<ArInvoiceDetail>>> Replace(long id, ArInvoiceInput input) =>
        Created(await svc.CreateReplacementAsync(id, input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<ArInvoiceDetail>>> Update(long id, ArInvoiceInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/post")] public async Task<ActionResult<ApiResponse<ArInvoiceDetail>>> Post(long id) => Ok(await svc.PostAsync(id));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<ArInvoiceDetail>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelAsync(id, input.Reason));
}

[Route("api/receipt-vouchers")]
public sealed class ReceiptVouchersController(ReceiptVoucherService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<ReceiptVoucherListItem>>>> List([FromQuery] ReceiptVoucherQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("summary")] public async Task<ActionResult<ApiResponse<ReceiptVoucherSummary>>> Summary([FromQuery] ReceiptVoucherQuery q) => Ok(await svc.SummaryAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<ReceiptVoucherDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<ReceiptVoucherDetail>>> Create(ReceiptVoucherInput input) => Created(await svc.CreateAsync(input));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<ReceiptVoucherDetail>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelAsync(id, input.Reason));
    [HttpPost("{id:long}/allocate")] public async Task<ActionResult<ApiResponse<ReceiptVoucherDetail>>> Allocate(long id, ReceiptAllocateInput input) => Ok(await svc.AllocateAsync(id, input));
    [HttpPost("{id:long}/refund")] public async Task<ActionResult<ApiResponse<ReceiptVoucherDetail>>> Refund(long id, ReceiptRefundInput input) => Ok(await svc.RefundAsync(id, input));
}

[Route("api/cash-vouchers")]
public sealed class CashVouchersController(CashVoucherService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<CashVoucherListItem>>>> List([FromQuery] CashVoucherQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("summary")] public async Task<ActionResult<ApiResponse<CashVoucherSummary>>> Summary([FromQuery] CashVoucherQuery q) => Ok(await svc.SummaryAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<CashVoucherDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    /// <summary>Optional <c>Idempotency-Key</c> header (M-18): the same key returns the voucher created the first time.</summary>
    [HttpPost] public async Task<ActionResult<ApiResponse<CashVoucherDetail>>> Create(CashVoucherInput input,
        [FromHeader(Name = Conbase.Application.Abstractions.IdempotencyGuard.HeaderName)] string? idempotencyKey = null) => Created(await svc.CreateAsync(input, idempotencyKey));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<CashVoucherDetail>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelAsync(id, input.Reason));
    /// <summary>Replaces the project allocation of an other payment (bank fee, loan interest…); posts / reverses the project ledger.</summary>
    [HttpPut("{id:long}/allocations")] public async Task<ActionResult<ApiResponse<CashVoucherDetail>>> Allocate(long id, CashVoucherAllocationInput input) => Ok(await svc.AllocateAsync(id, input));
    /// <summary>Proposes a split by percent / cost / revenue / contract value (V050); saves nothing.</summary>
    [HttpPost("{id:long}/allocation-proposal")] public async Task<ActionResult<ApiResponse<AllocationProposal>>> ProposeAllocation(long id, AllocationProposalInput input) => Ok(await svc.ProposeAllocationAsync(id, input));
}

[Route("api/cash-counts")]
public sealed class CashCountsController(CashCountService svc, CashCountScheduleService schedules) : ApiControllerBase
{
    /// <summary>Cash funds with their periodic count schedule and due status (V050).</summary>
    [HttpGet("schedules")] public async Task<ActionResult<ApiResponse<IReadOnlyList<CashCountScheduleDto>>>> Schedules() => Ok(await schedules.ListAsync());
    [HttpGet("schedules/staff")] public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Workflow.UserPick>>>> ScheduleStaff([FromQuery] string? search) => Ok(await schedules.StaffAsync(search));
    [HttpPut("schedules/{bankAccountId:long}")] public async Task<ActionResult<ApiResponse<CashCountScheduleDto>>> SaveSchedule(long bankAccountId, CashCountScheduleInput input) => Ok(await schedules.SaveAsync(bankAccountId, input));
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<CashCountListItem>>>> List([FromQuery] CashCountQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<CashCountDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<CashCountDetail>>> Create(CashCountInput input) => Created(await svc.CreateAsync(input));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<CashCountDetail>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelAsync(id, input.Reason));
}

[Route("api/bank-accounts")]
public sealed class BankAccountsController(BankService svc, BankBookService book) : ApiControllerBase
{
    public sealed record StatusInput(string Status);

    [HttpGet] public async Task<ActionResult<ApiResponse<IReadOnlyList<BankAccountDto>>>> List([FromQuery] bool activeOnly = false) => Ok(await svc.ListAsync(activeOnly));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<BankAccountDto>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<BankAccountDto>>> Create(BankAccountInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<BankAccountDto>>> Update(long id, BankAccountInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/status")] public async Task<ActionResult<ApiResponse<BankAccountDto>>> Status(long id, StatusInput input) => Ok(await svc.SetStatusAsync(id, input.Status));
    [HttpGet("{id:long}/transactions")] public async Task<ActionResult<ApiResponse<PagedResult<BankTxnDto>>>> Transactions(long id, [FromQuery] BankTxnQuery q) => Ok(await svc.TransactionsAsync(id, q));
    /// <summary>Sổ quỹ tiền mặt / sổ tiền gửi ngân hàng of the account for a period (posted movements, running balance).</summary>
    [HttpGet("{id:long}/book")] public async Task<ActionResult<ApiResponse<BankBook>>> Book(long id, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to) => Ok(await book.GetAsync(id, from, to));
    [HttpPost("{id:long}/transactions")] public async Task<ActionResult<ApiResponse<BankTxnDto>>> AddTransaction(long id, BankTxnInput input) => Created(await svc.AddTransactionAsync(id, input));

    [HttpPost("{id:long}/transactions/{txnId:long}/void")]
    public async Task<ActionResult<ApiResponse<bool>>> Void(long id, long txnId, ReasonInput input)
    {
        await svc.VoidTransactionAsync(id, txnId, input.Reason);
        return Ok(true);
    }
}

[Route("api/payment-plans")]
public sealed class PaymentPlansController(PaymentPlanService svc, PaymentOrderService orders) : ApiControllerBase
{
    public sealed record NoteInput(string? Note);

    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<PlanListItem>>>> List([FromQuery] ListQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<PlanDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<PlanDetail>>> Create(PlanInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<PlanDetail>>> UpdateNote(long id, NoteInput input) => Ok(await svc.UpdateNoteAsync(id, input.Note));
    [HttpPost("{id:long}/lines")] public async Task<ActionResult<ApiResponse<PlanDetail>>> AddLine(long id, PlanLineInput input) => Created(await svc.AddLineAsync(id, input));
    [HttpPut("{id:long}/lines/{lineId:long}")] public async Task<ActionResult<ApiResponse<PlanDetail>>> UpdateLine(long id, long lineId, PlanLineUpdate input) => Ok(await svc.UpdateLineAsync(id, lineId, input));
    [HttpDelete("{id:long}/lines/{lineId:long}")] public async Task<ActionResult<ApiResponse<PlanDetail>>> RemoveLine(long id, long lineId) => Ok(await svc.RemoveLineAsync(id, lineId));
    [HttpPost("{id:long}/lines/{lineId:long}/approved-amount")] public async Task<ActionResult<ApiResponse<PlanDetail>>> Approve(long id, long lineId, LineApprovalInput input) => Ok(await svc.SetApprovedAmountAsync(id, lineId, input));
    [HttpPost("{id:long}/lines/{lineId:long}/order")] public async Task<ActionResult<ApiResponse<PaymentOrderDto>>> Order(long id, long lineId, CreateOrderInput input,
        [FromHeader(Name = Conbase.Application.Abstractions.IdempotencyGuard.HeaderName)] string? idempotencyKey = null) => Created(await orders.CreateAsync(id, lineId, input, idempotencyKey));
    [HttpPost("{id:long}/submit")] public async Task<ActionResult<ApiResponse<PlanDetail>>> Submit(long id) => Ok(await svc.SubmitAsync(id));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<PlanDetail>>> Cancel(long id) => Ok(await svc.CancelAsync(id));
    [HttpPost("{id:long}/close")] public async Task<ActionResult<ApiResponse<PlanDetail>>> Close(long id) => Ok(await svc.CloseAsync(id));
}

[Route("api/payment-orders")]
public sealed class PaymentOrdersController(PaymentOrderService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<PaymentOrderDto>>>> List([FromQuery] PaymentOrderQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<PaymentOrderDto>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost("{id:long}/sent")] public async Task<ActionResult<ApiResponse<PaymentOrderDto>>> Sent(long id) => Ok(await svc.MarkSentAsync(id));
    [HttpPost("{id:long}/confirm")] public async Task<ActionResult<ApiResponse<PaymentOrderDto>>> Confirm(long id, ConfirmOrderInput input) => Ok(await svc.ConfirmAsync(id, input));
    [HttpPost("{id:long}/fail")] public async Task<ActionResult<ApiResponse<PaymentOrderDto>>> Fail(long id, ReasonInput input) => Ok(await svc.FailAsync(id, input.Reason));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<PaymentOrderDto>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelAsync(id, input.Reason));
}

[Route("api")]
public sealed class BudgetsController(BudgetService svc) : ApiControllerBase
{
    [HttpGet("finance/fiscal-periods")] public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Admin.FiscalPeriodDto>>>> Periods() => Ok(await svc.PeriodsAsync());
    [HttpGet("finance/cost-codes")] public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Estimates.CostCodeDto>>>> CostCodes() => Ok(await svc.CostCodesAsync());
    [HttpGet("projects/{projectId:long}/budgets")] public async Task<ActionResult<ApiResponse<IReadOnlyList<BudgetListItem>>>> List(long projectId) => Ok(await svc.ListAsync(projectId));
    [HttpPost("projects/{projectId:long}/budgets")] public async Task<ActionResult<ApiResponse<BudgetDetail>>> Create(long projectId) => Created(await svc.CreateAsync(projectId));
    [HttpGet("budgets/{id:long}")] public async Task<ActionResult<ApiResponse<BudgetDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPut("budgets/{id:long}")] public async Task<ActionResult<ApiResponse<BudgetDetail>>> Update(long id, BudgetInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("budgets/{id:long}/submit")] public async Task<ActionResult<ApiResponse<BudgetDetail>>> Submit(long id) => Ok(await svc.SubmitAsync(id));
    [HttpPost("budgets/{id:long}/cancel")] public async Task<ActionResult<ApiResponse<BudgetDetail>>> Cancel(long id) => Ok(await svc.CancelAsync(id));
    [HttpGet("projects/{projectId:long}/cost-report")] public async Task<ActionResult<ApiResponse<CostReport>>> Report(long projectId) => Ok(await svc.ReportAsync(projectId));
    [HttpGet("projects/{projectId:long}/cost-forecasts")] public async Task<ActionResult<ApiResponse<IReadOnlyList<ForecastDto>>>> Forecasts(long projectId) => Ok(await svc.ForecastsAsync(projectId));
    [HttpPost("projects/{projectId:long}/cost-forecasts")] public async Task<ActionResult<ApiResponse<IReadOnlyList<ForecastDto>>>> AddForecast(long projectId, ForecastInput input) => Created(await svc.AddForecastAsync(projectId, input));
    [HttpGet("projects/{projectId:long}/budget-estimates")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<BudgetEstimateOption>>>> Estimates(long projectId) => Ok(await svc.EstimateOptionsAsync(projectId));
    [HttpPost("budgets/{id:long}/from-estimate")]
    public async Task<ActionResult<ApiResponse<BudgetDetail>>> FromEstimate(long id, BudgetFromEstimateInput input) => Ok(await svc.FromEstimateAsync(id, input));

    [HttpGet("budgets/{id:long}/export")]
    public async Task<ExportActionResult> Export(long id)
    {
        var (headers, rows, no) = await svc.ExportAsync(id); // budget view permission + project scope
        var name = Excel.FileName("Ngân sách " + no);
        return await this.ExportAsync(new Sec.ExportRequest(Sec.ExportModules.Finance, Sec.ExportDocumentTypes.Budget, Sec.ExportFormats.Xlsx, name, no,
            "fin.Budget", id, RowCount: rows.Count), () => Task.FromResult(Excel.Build("Ngân sách " + no, headers, rows, name)));
    }

    /// <summary>Checks (apply=false) or loads (apply=true) an Excel / CSV file into a draft budget. Nothing is written when a row has an error.</summary>
    [HttpPost("budgets/{id:long}/import")][RequestSizeLimit(10_000_000)]
    public async Task<ActionResult<ApiResponse<BudgetImportResult>>> Import(long id, [FromForm] BudgetImportForm form)
    {
        if (form.File is null || form.File.Length == 0) throw ValidationException.For("file", "Chọn tệp Excel.");
        await using var stream = form.File.OpenReadStream();
        return Ok(await svc.ImportAsync(id, stream, form.File.FileName, form.RowVersion, form.Apply));
    }

    public sealed class BudgetImportForm
    {
        public IFormFile? File { get; set; }
        public bool Apply { get; set; }
        public string? RowVersion { get; set; }
    }

    [HttpGet("projects/{projectId:long}/labor-costs")] public async Task<ActionResult<ApiResponse<IReadOnlyList<LaborImportDto>>>> Labor(long projectId) => Ok(await svc.LaborImportsAsync(projectId));
    [HttpPost("projects/{projectId:long}/labor-costs")] public async Task<ActionResult<ApiResponse<IReadOnlyList<LaborImportDto>>>> ImportLabor(long projectId, LaborImportInput input) => Created(await svc.ImportLaborAsync(projectId, input));
    /// <summary>W2-02 (D7): site-diary person-days vs labour batches per fiscal period (read only).</summary>
    [HttpGet("projects/{projectId:long}/labor-reconciliation")] public async Task<ActionResult<ApiResponse<IReadOnlyList<LaborReconciliationRow>>>> LaborReconciliation(long projectId, [FromQuery] long? fiscalPeriodId) => Ok(await svc.LaborReconciliationAsync(projectId, fiscalPeriodId));
}

/// <summary>V064 / V065 cost control of a project: WBS × CBS budget, commitment, actual, forecast, EAC, and the cost entries behind a cell.</summary>
[Route("api/projects/{projectId:long}/cost-control")]
public sealed class CostControlController(CostControlService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<CostControl>>> Get(long projectId) => Ok(await svc.GetAsync(projectId));
    [HttpGet("entries")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CostControlEntry>>>> Entries(long projectId, [FromQuery] CostControlQuery q) => Ok(await svc.EntriesAsync(projectId, q));
    /// <summary>What-if: the project finishes later – extra time-related cost and the EAC / profit it gives (an estimate, nothing is saved).</summary>
    [HttpGet("delay-scenario")]
    public async Task<ActionResult<ApiResponse<DelayScenario>>> DelayScenario(long projectId, [FromQuery] int months) => Ok(await svc.DelayScenarioAsync(projectId, months));
}

/// <summary>V067 cost settlement of a WBS item / phase / project (approved by workflow; reopen through an approved request).</summary>
[Route("api")]
public sealed class CostSettlementController(CostSettlementService svc) : ApiControllerBase
{
    [HttpGet("projects/{projectId:long}/cost-settlements")]
    public async Task<ActionResult<ApiResponse<CostSettlementOverview>>> Overview(long projectId) => Ok(await svc.OverviewAsync(projectId));
    [HttpPost("projects/{projectId:long}/cost-settlements")]
    public async Task<ActionResult<ApiResponse<CostSettlementDetail>>> Create(long projectId, CostSettlementInput input) => Created(await svc.CreateAsync(projectId, input));
    [HttpGet("cost-settlements/{id:long}")]
    public async Task<ActionResult<ApiResponse<CostSettlementDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPut("cost-settlements/{id:long}")]
    public async Task<ActionResult<ApiResponse<CostSettlementDetail>>> Update(long id, CostSettlementUpdateInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("cost-settlements/{id:long}/submit")]
    public async Task<ActionResult<ApiResponse<CostSettlementDetail>>> Submit(long id, CostSettlementSubmitInput input) => Ok(await svc.SubmitAsync(id, input));
    [HttpPost("cost-settlements/{id:long}/cancel")]
    public async Task<ActionResult<ApiResponse<CostSettlementDetail>>> Cancel(long id, CostSettlementSubmitInput input) => Ok(await svc.CancelAsync(id, input));
    [HttpPost("cost-settlements/{id:long}/reopen")]
    public async Task<ActionResult<ApiResponse<CostSettlementDetail>>> Reopen(long id, CostSettlementReopenInput input) => Ok(await svc.RequestReopenAsync(id, input));
}

/// <summary>V066 commercial ↔ construction BOQ mapping (versions approved by workflow), profit by WBS / commercial line / contract, change orders.</summary>
[Route("api")]
public sealed class BoqMappingController(Conbase.Application.Estimates.BoqMappingService svc) : ApiControllerBase
{
    [HttpGet("projects/{projectId:long}/boq-mapping")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Estimates.BoqMappingOverview>>> Overview(long projectId) => Ok(await svc.OverviewAsync(projectId));
    [HttpPost("projects/{projectId:long}/boq-mapping")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Estimates.BoqMappingDetail>>> Create(long projectId, Conbase.Application.Estimates.BoqMappingCreateInput input) =>
        Created(await svc.CreateAsync(projectId, input));
    [HttpGet("boq-mappings/{id:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Estimates.BoqMappingDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPut("boq-mappings/{id:long}")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Estimates.BoqMappingDetail>>> Update(long id, Conbase.Application.Estimates.BoqMappingInput input) =>
        Ok(await svc.UpdateAsync(id, input));
    [HttpPost("boq-mappings/{id:long}/submit")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Estimates.BoqMappingDetail>>> Submit(long id) => Ok(await svc.SubmitAsync(id));
    [HttpPost("boq-mappings/{id:long}/cancel")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Estimates.BoqMappingDetail>>> Cancel(long id) => Ok(await svc.CancelAsync(id));
    [HttpGet("projects/{projectId:long}/profitability")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Estimates.Profitability>>> Profitability(long projectId) => Ok(await svc.ProfitabilityAsync(projectId));
    [HttpGet("projects/{projectId:long}/change-orders")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Estimates.ChangeOrderRow>>>> ChangeOrders(long projectId) =>
        Ok(await svc.ChangeOrdersAsync(projectId));
}

[Route("api/supplier-payment-requests")]
public sealed class SupplierPaymentRequestsController(SupplierPaymentService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<SupplierRequestListItem>>>> List([FromQuery] SupplierRequestQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("po/{poId:long}/position")]
    public async Task<ActionResult<ApiResponse<PoPaymentPosition>>> Position(long poId, [FromQuery] long? excludeRequestId) => Ok(await svc.PositionAsync(poId, excludeRequestId));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<SupplierRequestDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<SupplierRequestDetail>>> Create(SupplierRequestInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<SupplierRequestDetail>>> Update(long id, SupplierRequestInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/submit")] public async Task<ActionResult<ApiResponse<SupplierRequestDetail>>> Submit(long id) => Ok(await svc.SubmitAsync(id));
    [HttpPost("{id:long}/cancel")]
    public async Task<ActionResult<ApiResponse<SupplierRequestDetail>>> Cancel(long id, Conbase.Application.Rfqs.ReasonInput input) => Ok(await svc.CancelAsync(id, input));
}

[Route("api/expense-requests")]
public sealed class ExpenseRequestsController(ExpenseRequestService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<ExpenseRequestListItem>>>> List([FromQuery] ExpenseRequestQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<ExpenseRequestDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<ExpenseRequestDetail>>> Create(ExpenseRequestInput input,
        [FromHeader(Name = Conbase.Application.Abstractions.IdempotencyGuard.HeaderName)] string? idempotencyKey = null) => Created(await svc.CreateAsync(input, idempotencyKey));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<ExpenseRequestDetail>>> Update(long id, ExpenseRequestInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/submit")] public async Task<ActionResult<ApiResponse<ExpenseRequestDetail>>> Submit(long id) => Ok(await svc.SubmitAsync(id));
    [HttpPost("{id:long}/cancel")]
    public async Task<ActionResult<ApiResponse<ExpenseRequestDetail>>> Cancel(long id, Conbase.Application.Rfqs.ReasonInput input) => Ok(await svc.CancelAsync(id, input));
}

/// <summary>Bank connections: fetch an account's transactions from a bank API into statements (same matching as imported files).</summary>
[Route("api/bank-connections")]
public sealed class BankConnectionsController(BankConnectionService svc) : ApiControllerBase
{
    [HttpGet("providers")] public async Task<ActionResult<ApiResponse<IReadOnlyList<BankProviderDto>>>> Providers() => Ok(await svc.ProvidersAsync());
    [HttpGet] public async Task<ActionResult<ApiResponse<IReadOnlyList<BankConnectionDto>>>> List() => Ok(await svc.ListAsync());
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<BankConnectionDto>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpGet("{id:long}/runs")] public async Task<ActionResult<ApiResponse<IReadOnlyList<BankConnectionRunDto>>>> Runs(long id) => Ok(await svc.RunsAsync(id));
    /// <summary>Creates or updates the connection of input.BankAccountId (one per account). The secret is write-only.</summary>
    [HttpPost] public async Task<ActionResult<ApiResponse<BankConnectionDto>>> Save(BankConnectionInput input) => Ok(await svc.SaveAsync(input));
    /// <summary>Fetches now; a failed fetch is a run with status FAILED (200), not an error.</summary>
    [HttpPost("{id:long}/sync")] public async Task<ActionResult<ApiResponse<BankConnectionRunDto>>> Sync(long id) => Ok(await svc.SyncAsync(id));
    [HttpGet("{id:long}/webhook-events")] public async Task<ActionResult<ApiResponse<IReadOnlyList<BankWebhookEventDto>>>> WebhookEvents(long id) => Ok(await svc.WebhookEventsAsync(id));
    /// <summary>Generates (or replaces) the SePay webhook credential – API key or HMAC secret ({auth}); the key / secret is in this response only.</summary>
    [HttpPost("{id:long}/webhook-key")] public async Task<ActionResult<ApiResponse<WebhookKeyIssued>>> WebhookKey(long id, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] WebhookKeyInput? input) =>
        Ok(await svc.GenerateWebhookKeyAsync(id, input));
    [HttpDelete("{id:long}/webhook-key")] public async Task<ActionResult<ApiResponse<BankConnectionDto>>> RevokeWebhookKey(long id) => Ok(await svc.RevokeWebhookKeyAsync(id));
}

/// <summary>
/// SePay webhook receiver. No user session: the sender is authenticated by the connection's webhook key (Authorization: Apikey) on /webhook, or by
/// SePay's HMAC-SHA256 signature on /webhook/{hookId}; the connection decides the tenant (SePayWebhookService). Answers SePay's contract
/// {"success": true|false}. Bodies up to 64 KB, JSON or form, kept as raw bytes for the signature; rate-limited per address; optional sender IP
/// allow-list (Integrations:SePay:WebhookAllowedIps). The body, the key and the signature are never logged.
/// </summary>
[ApiController]
[Route("api/integrations/sepay")]
[AllowAnonymous]
public sealed class SePayWebhookController(SePayWebhookService svc, Conbase.Infrastructure.Integrations.SePayOptions options) : ControllerBase
{
    public const int MaxBody = 64 * 1024;

    [HttpPost("webhook"), EnableRateLimiting("webhook"), RequestSizeLimit(MaxBody)]
    public Task<IActionResult> Receive() => ReceiveAsync(null);

    /// <summary>
    /// HMAC-SHA256 webhooks (V082): the URL id finds the connection, the X-SePay-Signature / X-SePay-Timestamp headers authenticate it. The id is read
    /// from the route, not bound as a parameter: model binding would read a form body before the signed raw bytes could be kept.
    /// </summary>
    [HttpPost("webhook/{hookId}"), EnableRateLimiting("webhook"), RequestSizeLimit(MaxBody)]
    public Task<IActionResult> ReceiveSigned() => ReceiveAsync(RouteData.Values["hookId"] as string ?? "");

    private async Task<IActionResult> ReceiveAsync(string? hookId)
    {
        var ip = HttpContext.Connection.RemoteIpAddress;
        if (options.WebhookAllowedIps.Length > 0 && (ip is null || !options.WebhookAllowedIps.Any(a =>
                System.Net.IPAddress.TryParse(a, out var allowed) && allowed.Equals(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip))))
            return Reply(new WebhookReply(403, false, "Địa chỉ gửi không được phép."));
        byte[] raw;
        try
        {
            using var ms = new MemoryStream();
            await Request.Body.CopyToAsync(ms);
            if (ms.Length > MaxBody) return Reply(new WebhookReply(413, false, "Nội dung webhook quá lớn."));
            raw = ms.ToArray();
        }
        catch (Exception e) when (e is IOException or BadHttpRequestException) { return Reply(new WebhookReply(400, false, "Nội dung webhook không đọc được.")); }
        Request.Body = new MemoryStream(raw, writable: false);
        var fields = await ReadFieldsAsync();
        if (fields is null) return Reply(new WebhookReply(400, false, "Nội dung webhook không đọc được (JSON hoặc form)."));
        return Reply(await svc.ReceiveAsync(new SePayWebhookRequest(Request.Headers.Authorization.ToString(), hookId,
            Request.Headers["X-SePay-Signature"].ToString(), Request.Headers["X-SePay-Timestamp"].ToString(), raw, fields, ip?.ToString())));
    }

    private ObjectResult Reply(WebhookReply r) => StatusCode(r.StatusCode, new { success = r.Success, message = r.Message });

    /// <summary>Top-level fields as text (numbers kept as written); null when the body is neither a JSON object nor a form.</summary>
    private async Task<Dictionary<string, string?>?> ReadFieldsAsync()
    {
        try
        {
            if (Request.HasFormContentType)
            {
                var form = await Request.ReadFormAsync();
                return form.ToDictionary(k => k.Key, k => (string?)k.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            }
            using var doc = await System.Text.Json.JsonDocument.ParseAsync(Request.Body, new System.Text.Json.JsonDocumentOptions { MaxDepth = 8 });
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
            var d = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in doc.RootElement.EnumerateObject())
                d[p.Name] = p.Value.ValueKind switch
                {
                    System.Text.Json.JsonValueKind.String => p.Value.GetString(),
                    System.Text.Json.JsonValueKind.Number => p.Value.GetRawText(),
                    System.Text.Json.JsonValueKind.True => "true",
                    System.Text.Json.JsonValueKind.False => "false",
                    _ => null,
                };
            return d;
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidDataException or IOException or BadHttpRequestException) { return null; }
    }
}

/// <summary>Bank statement import and matching (đối chiếu sao kê). The file is read only to build lines; balances change only through documents.</summary>
[Route("api/bank-statements")]
public sealed class BankStatementsController(BankStatementService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<BankStatementListItem>>>> List([FromQuery] BankStatementQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<BankStatementDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpGet("{id:long}/lines")] public async Task<ActionResult<ApiResponse<PagedResult<StatementLineDto>>>> Lines(long id, [FromQuery] StatementLineQuery q) => Ok(await svc.LinesAsync(id, q));

    [HttpPost("preview"), RequestSizeLimit(BankStatementService.MaxFileSize + 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<StatementPreview>>> Preview([FromForm] ImportForm form) =>
        Ok(await svc.PreviewAsync(form.BankAccountId, form.ToFile(), form.ToMap()));

    [HttpPost, RequestSizeLimit(BankStatementService.MaxFileSize + 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<BankStatementDetail>>> Import([FromForm] ImportForm form) =>
        Created(await svc.ImportAsync(form.BankAccountId, form.ToFile(), form.ToMap(), form.Note));

    [HttpPost("{id:long}/auto-match")] public async Task<ActionResult<ApiResponse<BankStatementDetail>>> AutoMatch(long id) => Ok(await svc.AutoMatchAsync(id));

    [HttpDelete("{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(long id)
    {
        await svc.DeleteAsync(id);
        return Ok(true);
    }

    [HttpGet("lines/{lineId:long}/candidates")] public async Task<ActionResult<ApiResponse<StatementLineCandidates>>> Candidates(long lineId) => Ok(await svc.CandidatesAsync(lineId));
    [HttpPost("lines/{lineId:long}/match")] public async Task<ActionResult<ApiResponse<StatementLineDto>>> Match(long lineId, StatementMatchInput input) => Ok(await svc.MatchAsync(lineId, input));
    [HttpPost("lines/{lineId:long}/unmatch")] public async Task<ActionResult<ApiResponse<StatementLineDto>>> Unmatch(long lineId) => Ok(await svc.UnmatchAsync(lineId));
    [HttpPost("lines/{lineId:long}/ignore")] public async Task<ActionResult<ApiResponse<StatementLineDto>>> Ignore(long lineId, StatementIgnoreInput input) => Ok(await svc.IgnoreAsync(lineId, input));
    [HttpPost("lines/{lineId:long}/restore")] public async Task<ActionResult<ApiResponse<StatementLineDto>>> Restore(long lineId) => Ok(await svc.RestoreAsync(lineId));

    /// <summary>The file, the account and – when the user corrected the detected columns – the column map (zero-based columns, one-based header row).</summary>
    public sealed class ImportForm
    {
        public IFormFile? File { get; set; }
        public long BankAccountId { get; set; }
        public string? Note { get; set; }
        public int? HeaderRow { get; set; }
        public int? DateColumn { get; set; }
        public int? CreditColumn { get; set; }
        public int? DebitColumn { get; set; }
        public int? AmountColumn { get; set; }
        public int? ReferenceColumn { get; set; }
        public int? DescriptionColumn { get; set; }
        public int? CounterpartyNameColumn { get; set; }
        public int? CounterpartyAccountColumn { get; set; }
        public int? BalanceColumn { get; set; }

        public Conbase.Application.Documents.IncomingFile ToFile() => File is null
            ? throw ValidationException.For("file", "Chưa chọn tệp sao kê.")
            : new Conbase.Application.Documents.IncomingFile(File.FileName, File.ContentType, File.Length, File.OpenReadStream);

        public StatementColumnMap? ToMap() => HeaderRow is { } h && DateColumn is { } d
            ? new StatementColumnMap(h, d, CreditColumn, DebitColumn, AmountColumn, ReferenceColumn, DescriptionColumn, CounterpartyNameColumn, CounterpartyAccountColumn,
                BalanceColumn)
            : null;
    }
}
