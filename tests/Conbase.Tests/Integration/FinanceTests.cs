using System.Net;
using Dapper;
using Conbase.Application.Contracts;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Application.Projects;
using Conbase.Application.Purchasing;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Phase-5 builders: active project, approved contract with BOQ lines, bank account, approved weekly plan.</summary>
internal static class Fin
{
    private static int _week;

    /// <summary>A distinct future ISO week per call: plans are unique per company and week.</summary>
    public static string NextWeek() => DateOnly.FromDateTime(DateTime.Today).AddDays(7 * Interlocked.Increment(ref _week)).ToString("yyyy-MM-dd");

    public static async Task<ProjectDetail> ActiveProjectAsync(ConbaseFactory f, ApiClient admin, ApiClient director, long? pmUserId = null)
    {
        var investor = await TestData.CreateInvestorAsync(admin);
        if (pmUserId is null)
            pmUserId = (await admin.OkAsync(admin.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me"))).UserId;
        var project = await TestData.CreateProjectAsync(admin, investor.Id, pmUserId);
        var instanceId = await admin.OkAsync(admin.PostAsync<long>($"/api/projects/{project.Id}/submit-activation", null));
        await Commercial.ApproveAsync(director, instanceId);
        project = await admin.OkAsync(admin.GetAsync<ProjectDetail>($"/api/projects/{project.Id}"));
        Assert.Equal("ACTIVE", project.Status);
        return project;
    }

    public static async Task<ContractDetail> ContractAsync(ApiClient admin, ApiClient director, string type, long projectId, long partnerId,
        (long BoqItemId, decimal Qty, decimal Price)[] lines, decimal vat, decimal advance, decimal retention, int warrantyMonths = 12)
    {
        var c = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = type, projectId, partnerId, contractName = "Hợp đồng " + TestData.Unique("C"), signedDate = "2026-01-10", currencyCode = "VND",
            originalValue = 0m, vatRate = vat, advancePercent = advance, retentionPercent = retention, warrantyMonths, pricingType = "UNIT_PRICE",
            lines = lines.Select(l => new { boqItemId = l.BoqItemId, quantity = l.Qty, unitPrice = l.Price }).ToArray(),
            paymentTerms = new object[]
            {
                new { description = "Thanh toán theo khối lượng nghiệm thu", termType = "PROGRESS", percent = 100m, dueDays = 15 },
            },
        }));
        c = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{c.Id}/submit", null));
        await Commercial.ApproveAsync(director, c.WorkflowInstanceId!.Value);
        c = await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{c.Id}"));
        Assert.Equal("ACTIVE", c.Status);
        return c;
    }

    public static Task<BankAccountDto> BankAsync(ApiClient api, decimal opening, decimal minimum = 0m) =>
        api.OkAsync(api.PostAsync<BankAccountDto>("/api/bank-accounts", new
        {
            accountCode = TestData.Unique("TK"), bankName = "Vietcombank", bankBranch = "CN Sài Gòn", accountNo = TestData.Unique("0071"),
            accountName = "Công ty CP Xây dựng", currencyCode = "VND", openingBalance = opening, openingDate = "2026-01-01", minimumBalance = minimum,
        }));

    public static async Task<AcceptanceDetail> ApprovedAcceptanceAsync(ApiClient api, ApiClient director, string type, long projectId, long? contractId,
        long boqItemId, decimal qty)
    {
        var a = await api.OkAsync(api.PostAsync<AcceptanceDetail>("/api/acceptances", new
        {
            acceptanceType = type, projectId, contractId, lines = new[] { new { boqItemId, quantity = qty, note = (string?)null } },
        }));
        a = await api.OkAsync(api.PostAsync<AcceptanceDetail>($"/api/acceptances/{a.Id}/submit", null));
        await Commercial.ApproveAsync(director, a.WorkflowInstanceId!.Value);
        return await api.OkAsync(api.GetAsync<AcceptanceDetail>($"/api/acceptances/{a.Id}"));
    }

    /// <summary>Plan with one line for the payable, submitted and approved by the director.</summary>
    public static async Task<PlanDetail> ApprovedPlanAsync(ApiClient admin, ApiClient director, long payableId, decimal amount, long bankId)
    {
        var plan = await admin.OkAsync(admin.PostAsync<PlanDetail>("/api/payment-plans", new { weekDate = NextWeek(), note = "Kế hoạch chi tuần" }));
        plan = await admin.OkAsync(admin.PostAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/lines", new { payableId, amount, priority = "HIGH", sourceBankAccountId = bankId }));
        plan = await admin.OkAsync(admin.PostAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/submit", null));
        await Commercial.ApproveAsync(director, plan.WorkflowInstanceId!.Value);
        plan = await admin.OkAsync(admin.GetAsync<PlanDetail>($"/api/payment-plans/{plan.Id}"));
        Assert.Equal("APPROVED", plan.Status);
        return plan;
    }

    public static async Task<ApiClient> AccountantAsync(ConbaseFactory f, ApiClient admin)
    {
        var u = await TestData.CreateUserAsync(f, admin, "acc", [("ACCOUNTANT", "COMPANY", null)]);
        return await f.LoginAsync(u.UserName, TestData.Password);
    }
}

[Collection("api")]
public class PaymentFlowTests(ConbaseFactory f)
{
    [Fact]
    public async Task Subcontract_acceptance_to_claim_to_payment_cannot_pay_twice_and_only_a_second_user_confirms_cash_out()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a1 = boq.Items.Single(i => i.ItemNo == "A.1");
        var (sub, _) = await Commercial.SupplierAsync(f, admin, "Thầu phụ móng", "SUBCONTRACTOR");
        // 60 m3 × 1.2M = 72M; advance 10 %, retention 5 %, VAT 8 %
        var contract = await Fin.ContractAsync(admin, director, "SUBCONTRACT", project.Id, sub.PartnerId, [(a1.Id, 60m, 1_200_000m)], 8m, 10m, 5m);
        Assert.Equal(72_000_000m, contract.CurrentValue);

        // ---- acceptance: never beyond the contract quantity, pending acceptances count too
        var over = await admin.PostAsync<AcceptanceDetail>("/api/acceptances", new
        {
            acceptanceType = "SUBCONTRACTOR", projectId = project.Id, contractId = contract.Id, lines = new[] { new { boqItemId = a1.Id, quantity = 61m } },
        });
        Assert.Equal("ACCEPTANCE_EXCEEDS_CONTRACT", over.Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<AcceptanceDetail>("/api/acceptances", new
        {
            acceptanceType = "INVESTOR", projectId = project.Id, contractId = contract.Id, lines = new[] { new { boqItemId = a1.Id, quantity = 1m } },
        })).Status); // type must match the contract

        var acc1 = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", new
        {
            acceptanceType = "SUBCONTRACTOR", projectId = project.Id, contractId = contract.Id, lines = new[] { new { boqItemId = a1.Id, quantity = 30m } },
        }));
        Assert.Equal(36_000_000m, acc1.TotalAmount);
        acc1 = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{acc1.Id}/submit", null));
        var acc2 = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", new
        {
            acceptanceType = "SUBCONTRACTOR", projectId = project.Id, contractId = contract.Id, lines = new[] { new { boqItemId = a1.Id, quantity = 35m } },
        }));
        Assert.Equal("ACCEPTANCE_EXCEEDS_CONTRACT", (await admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{acc2.Id}/submit", null)).Error!.Code); // 30 pending + 35 > 60
        acc2 = await admin.OkAsync(admin.PutAsync<AcceptanceDetail>($"/api/acceptances/{acc2.Id}", new
        {
            acceptanceType = "SUBCONTRACTOR", projectId = project.Id, contractId = contract.Id, lines = new[] { new { boqItemId = a1.Id, quantity = 20m } },
            rowVersion = acc2.RowVersion,
        }));
        await Commercial.ApproveAsync(director, acc1.WorkflowInstanceId!.Value);
        acc2 = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{acc2.Id}/submit", null));
        await Commercial.ApproveAsync(director, acc2.WorkflowInstanceId!.Value);
        acc1 = await admin.OkAsync(admin.GetAsync<AcceptanceDetail>($"/api/acceptances/{acc1.Id}"));
        Assert.Equal(("APPROVED", 36_000_000m), (acc1.Status, acc1.LedgerIncurred));
        var summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal(60_000_000m, summary.IncurredCost);
        Assert.True(summary.AcceptanceReconciled);

        // ---- advance: once per contract, at most CurrentValue × 10 %
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<PayableDetail>($"/api/contracts/{contract.Id}/advance", new { amount = 8_000_000m })).Status);
        var advance = await admin.OkAsync(admin.PostAsync<PayableDetail>($"/api/contracts/{contract.Id}/advance", new { }));
        Assert.Equal((7_200_000m, "ADVANCE", "OPEN"), (advance.Amount, advance.SourceType, advance.Status));
        Assert.Equal("ADVANCE_EXISTS", (await admin.PostAsync<PayableDetail>($"/api/contracts/{contract.Id}/advance", new { })).Error!.Code);

        // ---- bank account and weekly plan: a payable cannot be scheduled beyond its open amount, in this plan or another
        var bank = await Fin.BankAsync(admin, 500_000_000m, 10_000_000m);
        Assert.Equal(490_000_000m, bank.Available);
        var plan = await admin.OkAsync(admin.PostAsync<PlanDetail>("/api/payment-plans", new { weekDate = Fin.NextWeek() }));
        Assert.Equal("PAYABLE_OVER_SCHEDULED", (await admin.PostAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/lines", new
        {
            payableId = advance.Id, amount = 7_200_001m, sourceBankAccountId = bank.Id,
        })).Error!.Code);
        plan = await admin.OkAsync(admin.PostAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/lines", new { payableId = advance.Id, amount = 7_200_000m, sourceBankAccountId = bank.Id }));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/lines", new { payableId = advance.Id, amount = 1m })).Status);
        var other = await admin.OkAsync(admin.PostAsync<PlanDetail>("/api/payment-plans", new { weekDate = Fin.NextWeek() }));
        Assert.Equal("PAYABLE_OVER_SCHEDULED", (await admin.PostAsync<PlanDetail>($"/api/payment-plans/{other.Id}/lines", new { payableId = advance.Id, amount = 1m })).Error!.Code);
        await admin.OkAsync(admin.PostAsync<PlanDetail>($"/api/payment-plans/{other.Id}/cancel", null));
        Assert.Equal(7_200_000m, (await admin.OkAsync(admin.GetAsync<PayableDetail>($"/api/payables/{advance.Id}"))).ScheduledAmount);

        plan = await admin.OkAsync(admin.PostAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/submit", null));
        var line = plan.Lines.Single();
        // the plan's author cannot adjust the approved amount; the director (approver) can
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/lines/{line.Id}/approved-amount", new { approvedAmount = 7_000_000m })).Status);
        plan = await director.OkAsync(director.PostAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/lines/{line.Id}/approved-amount", new { approvedAmount = 7_200_000m }));
        await Commercial.ApproveAsync(director, plan.WorkflowInstanceId!.Value);

        // ---- payment order: one live order per line; the maker cannot confirm; SENT_TO_BANK is not payment
        var order = await admin.OkAsync(admin.PostAsync<PaymentOrderDto>($"/api/payment-plans/{plan.Id}/lines/{line.Id}/order", new { }));
        Assert.Equal(("CREATED", 7_200_000m, bank.Id), (order.Status, order.Amount, order.BankAccountId));
        Assert.Equal("ORDER_EXISTS", (await admin.PostAsync<PaymentOrderDto>($"/api/payment-plans/{plan.Id}/lines/{line.Id}/order", new { })).Error!.Code);
        order = await admin.OkAsync(admin.PostAsync<PaymentOrderDto>($"/api/payment-orders/{order.Id}/sent", null));
        Assert.Equal("SENT_TO_BANK", order.Status);
        Assert.Equal(0m, (await admin.OkAsync(admin.GetAsync<PayableDetail>($"/api/payables/{advance.Id}"))).PaidAmount);
        Assert.Equal(500_000_000m, (await admin.OkAsync(admin.GetAsync<BankAccountDto>($"/api/bank-accounts/{bank.Id}"))).Balance);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync<PaymentOrderDto>($"/api/payment-orders/{order.Id}/confirm", new { bankReference = "FT001" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<PaymentOrderDto>($"/api/payment-orders/{order.Id}/confirm", new { bankReference = " " })).Status);
        var ref1 = TestData.Unique("FT");
        order = await accountant.OkAsync(accountant.PostAsync<PaymentOrderDto>($"/api/payment-orders/{order.Id}/confirm", new { bankReference = ref1 }));
        Assert.Equal("CONFIRMED", order.Status);
        Assert.NotNull(order.VoucherNo);
        Assert.Equal("ALREADY_CONFIRMED", (await accountant.PostAsync<PaymentOrderDto>($"/api/payment-orders/{order.Id}/confirm", new { bankReference = ref1 })).Error!.Code);
        advance = await admin.OkAsync(admin.GetAsync<PayableDetail>($"/api/payables/{advance.Id}"));
        Assert.Equal(("PAID", 7_200_000m, 0m, 0m), (advance.Status, advance.PaidAmount, advance.ScheduledAmount, advance.OpenAmount));
        Assert.Single(advance.Payments);
        Assert.Equal(492_800_000m, (await admin.OkAsync(admin.GetAsync<BankAccountDto>($"/api/bank-accounts/{bank.Id}"))).Balance);
        Assert.Equal("CLOSED", (await admin.OkAsync(admin.GetAsync<PlanDetail>($"/api/payment-plans/{plan.Id}"))).Status);

        // ---- payment claim: figures from the contract, each acceptance claimed once
        var preview = await admin.OkAsync(admin.PostAsync<ClaimPreview>("/api/payment-claims/preview", new { contractId = contract.Id, acceptanceIds = new[] { acc1.Id, acc2.Id } }));
        Assert.Equal((60_000_000m, 6_000_000m, 7_200_000m, 3_000_000m, 4_800_000m, 55_800_000m),
            (preview.GrossAmount, preview.AdvanceRecovery, preview.AdvanceOutstanding, preview.RetentionAmount, preview.VatAmount, preview.NetAmount));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ClaimDetail>("/api/payment-claims", new
        {
            contractId = contract.Id, acceptanceIds = new[] { acc1.Id, acc2.Id }, advanceRecovery = 7_300_000m,
        })).Status); // cannot recover more than the advance outstanding
        var claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>("/api/payment-claims", new
        {
            contractId = contract.Id, acceptanceIds = new[] { acc1.Id, acc2.Id }, advanceRecovery = 7_200_000m,
        }));
        Assert.Equal((1, 54_600_000m), (claim.PeriodNo, claim.NetAmount));
        Assert.Equal("ACCEPTANCE_ALREADY_CLAIMED", (await admin.PostAsync<ClaimDetail>("/api/payment-claims", new { contractId = contract.Id, acceptanceIds = new[] { acc1.Id } })).Error!.Code);
        // an acceptance in a claim cannot be revoked
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await director.PostAsync<AcceptanceDetail>($"/api/acceptances/{acc1.Id}/revoke", new { reason = "Sai khối lượng" })).Status);
        claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}/submit", null));
        await Commercial.ApproveAsync(director, claim.WorkflowInstanceId!.Value);
        claim = await admin.OkAsync(admin.GetAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}"));
        Assert.Equal(("CERTIFIED", 54_600_000m), (claim.Status, claim.DebtAmount));
        var payable = await admin.OkAsync(admin.GetAsync<PayableDetail>($"/api/payables/{claim.PayableId}"));
        Assert.Equal(("PAYMENT_CLAIM", 54_600_000m), (payable.SourceType, payable.Amount));

        // the contract cannot be settled while the claim is unpaid
        var draft = await admin.OkAsync(admin.PostAsync<SettlementDetail>($"/api/contracts/{contract.Id}/settlement", new { }));
        Assert.Equal("CLAIM_UNPAID", (await admin.PostAsync<SettlementDetail>($"/api/settlements/{draft.Id}/submit", null)).Error!.Code);
        // liquidation minutes (V046): numbered on the first save, everything editable while the settlement is a draft
        var minutes = await admin.OkAsync(admin.PutAsync<LiquidationDto>($"/api/settlements/{draft.Id}/liquidation", new
        {
            place = "Văn phòng công ty", ownerRepName = "Nguyễn Văn A", ownerRepTitle = "Giám đốc", partnerRepName = "Trần Văn B", partnerRepTitle = "Giám đốc", note = "Hai bên không còn khiếu nại",
        }));
        Assert.StartsWith("BBTL", minutes.LiquidationNo);
        Assert.True(minutes.CompanyIsPartyA); // subcontract: the company orders the work
        Assert.Equal(("Nguyễn Văn A", "Hai bên không còn khiếu nại"), (minutes.OwnerRepName, minutes.Note));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<LiquidationDto>($"/api/settlements/{draft.Id}/liquidation", new { place = new string('x', 256) })).Status);

        // ---- second plan: a failed transfer frees the line for a new order; a bank reference is never recorded twice
        var plan2 = await Fin.ApprovedPlanAsync(admin, director, payable.Id, payable.Amount, bank.Id);
        var line2 = plan2.Lines.Single();
        var failed = await admin.OkAsync(admin.PostAsync<PaymentOrderDto>($"/api/payment-plans/{plan2.Id}/lines/{line2.Id}/order", new { }));
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<PaymentOrderDto>($"/api/payment-orders/{failed.Id}/fail", new { reason = "" })).Status);
        failed = await accountant.OkAsync(accountant.PostAsync<PaymentOrderDto>($"/api/payment-orders/{failed.Id}/fail", new { reason = "Sai số tài khoản thụ hưởng" }));
        Assert.Equal("FAILED", failed.Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await accountant.PostAsync<PaymentOrderDto>($"/api/payment-orders/{failed.Id}/confirm", new { bankReference = TestData.Unique("FT") })).Status);
        var order2 = await admin.OkAsync(admin.PostAsync<PaymentOrderDto>($"/api/payment-plans/{plan2.Id}/lines/{line2.Id}/order", new { }));
        Assert.Equal("DUPLICATE_BANK_REFERENCE", (await accountant.PostAsync<PaymentOrderDto>($"/api/payment-orders/{order2.Id}/confirm", new { bankReference = ref1 })).Error!.Code);
        order2 = await accountant.OkAsync(accountant.PostAsync<PaymentOrderDto>($"/api/payment-orders/{order2.Id}/confirm", new { bankReference = TestData.Unique("FT") }));
        Assert.Equal("CONFIRMED", order2.Status);
        payable = await admin.OkAsync(admin.GetAsync<PayableDetail>($"/api/payables/{payable.Id}"));
        Assert.Equal(("PAID", 54_600_000m), (payable.Status, payable.PaidAmount));
        Assert.Equal(500_000_000m - 7_200_000m - 54_600_000m, (await admin.OkAsync(admin.GetAsync<BankAccountDto>($"/api/bank-accounts/{bank.Id}"))).Balance);
        var txns = await admin.OkAsync(admin.GetAsync<PagedResult<BankTxnDto>>($"/api/bank-accounts/{bank.Id}/transactions"));
        Assert.Equal(2, txns.Items.Count(t => t.Direction == "OUT"));

        summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal(61_800_000m, summary.SettledCost);
        Assert.True(summary.PaymentReconciled);
        Assert.Equal(summary.PaymentSettledDocuments, summary.PaymentSettledLedger);

        // ---- final settlement: committed cost aligned to accepted value, retention becomes a payable after the warranty, contract liquidated
        var settlement = await admin.OkAsync(admin.PostAsync<SettlementDetail>($"/api/contracts/{contract.Id}/settlement", new { note = "Quyết toán thầu phụ" }));
        Assert.Equal((draft.Id, 60_000_000m, 3_000_000m, "DRAFT"), (settlement.Id, settlement.AcceptedValue, settlement.RetentionValue, settlement.Status));
        settlement = await admin.OkAsync(admin.PostAsync<SettlementDetail>($"/api/settlements/{settlement.Id}/submit", null));
        await Commercial.ApproveAsync(director, settlement.WorkflowInstanceId!.Value);
        settlement = await admin.OkAsync(admin.GetAsync<SettlementDetail>($"/api/settlements/{settlement.Id}"));
        Assert.Equal("APPROVED", settlement.Status);
        Assert.NotNull(settlement.RetentionDebtId);
        var retention = await admin.OkAsync(admin.GetAsync<PayableDetail>($"/api/payables/{settlement.RetentionDebtId}"));
        Assert.Equal(("RETENTION_RELEASE", 3_000_000m), (retention.SourceType, retention.Amount));
        Assert.Equal("LIQUIDATED", (await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{contract.Id}"))).Status);
        var printed = await admin.OkAsync(admin.GetAsync<LiquidationDto>($"/api/settlements/{settlement.Id}/liquidation"));
        Assert.Equal((minutes.LiquidationNo, "APPROVED", 60_000_000m, 3_000_000m), (printed.LiquidationNo, printed.LiquidationStatus, printed.AcceptedValue, printed.RetentionValue));
        Assert.Equal(printed.AcceptedValue - printed.PaidValue - printed.RetentionValue, printed.Remaining);
        Assert.Equal((retention.PayableNo, retention.DueDate), (printed.RetentionDebtNo, printed.RetentionDueDate));
        Assert.Equal("Quyết toán thầu phụ", printed.Note);
        // approved: the agreed terms are frozen, representatives / place can still be completed for signing
        Assert.Equal("INVALID_STATUS", (await admin.PutAsync<LiquidationDto>($"/api/settlements/{settlement.Id}/liquidation", new { note = "Sửa sau khi duyệt" })).Error!.Code);
        printed = await admin.OkAsync(admin.PutAsync<LiquidationDto>($"/api/settlements/{settlement.Id}/liquidation", new
        {
            place = "Công trường", ownerRepName = "Nguyễn Văn C", ownerRepTitle = "Phó giám đốc", partnerRepName = "Trần Văn B", partnerRepTitle = "Giám đốc", note = "Quyết toán thầu phụ",
        }));
        Assert.Equal(("Công trường", "Nguyễn Văn C", minutes.LiquidationNo), (printed.Place, printed.OwnerRepName, printed.LiquidationNo));
        summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal(60_000_000m, summary.CommittedCost);
        Assert.True(summary.ContractReconciled);
        // a liquidated contract is not settled again
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsync<SettlementDetail>($"/api/contracts/{contract.Id}/settlement", new { })).Status);
    }

    [Fact]
    public async Task Plan_approval_is_refused_when_cash_does_not_cover_it_and_rejection_releases_the_schedule()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a2 = boq.Items.Single(i => i.ItemNo == "A.2");
        var (sub, _) = await Commercial.SupplierAsync(f, admin, "Thầu phụ lớn", "SUBCONTRACTOR");
        // 20 × 1,000 billion – the 30 % advance (6,000 billion) is far beyond any test bank balance
        var contract = await Fin.ContractAsync(admin, director, "SUBCONTRACT", project.Id, sub.PartnerId, [(a2.Id, 20m, 1_000_000_000_000m)], 8m, 30m, 0m);
        var advance = await admin.OkAsync(admin.PostAsync<PayableDetail>($"/api/contracts/{contract.Id}/advance", new { }));
        var bank = await Fin.BankAsync(admin, 1_000_000m);

        var plan = await admin.OkAsync(admin.PostAsync<PlanDetail>("/api/payment-plans", new { weekDate = Fin.NextWeek() }));
        Assert.Equal("PLAN_WEEK_EXISTS", (await admin.PostAsync<PlanDetail>("/api/payment-plans", new { weekDate = plan.WeekStart.ToString("yyyy-MM-dd") })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<PlanDetail>("/api/payment-plans", new { weekDate = "2020-01-06" })).Status);
        plan = await admin.OkAsync(admin.PostAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/lines", new { payableId = advance.Id, amount = advance.Amount, sourceBankAccountId = bank.Id }));
        plan = await admin.OkAsync(admin.PostAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/submit", null));

        var tasks = await director.OkAsync(director.GetAsync<PagedResult<Conbase.Application.Workflow.TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        var task = Assert.Single(tasks.Items, t => t.InstanceId == plan.WorkflowInstanceId);
        var approve = await director.PostAsync<object>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "APPROVE", comment = "OK" });
        Assert.Equal("INSUFFICIENT_FUNDS", approve.Error!.Code);
        Assert.Equal("PENDING_APPROVAL", (await admin.OkAsync(admin.GetAsync<PlanDetail>($"/api/payment-plans/{plan.Id}"))).Status);
        // no order can be made from an unapproved plan
        Assert.Equal("PLAN_NOT_APPROVED", (await admin.PostAsync<PaymentOrderDto>($"/api/payment-plans/{plan.Id}/lines/{plan.Lines.Single().Id}/order", new { })).Error!.Code);

        await director.OkAsync(director.PostAsync<object>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "REJECT", comment = "Không đủ tiền" }));
        Assert.Equal("REJECTED", (await admin.OkAsync(admin.GetAsync<PlanDetail>($"/api/payment-plans/{plan.Id}"))).Status);
        Assert.Equal(0m, (await admin.OkAsync(admin.GetAsync<PayableDetail>($"/api/payables/{advance.Id}"))).ScheduledAmount);

        // a manual bank transaction cannot overdraw the account below zero
        Assert.Equal("INSUFFICIENT_BALANCE", (await admin.PostAsync<BankTxnDto>($"/api/bank-accounts/{bank.Id}/transactions", new
        {
            direction = "OUT", amount = 2_000_000m, description = "Phí", reference = TestData.Unique("PH"),
        })).Error!.Code);
        // an unscheduled payable can be cancelled (never deleted)
        advance = await admin.OkAsync(admin.PostAsync<PayableDetail>($"/api/payables/{advance.Id}/cancel", new { reason = "Thương lượng lại" }));
        Assert.Equal("CANCELLED", advance.Status);
    }

    [Fact]
    public async Task Concurrent_orders_and_confirmations_of_the_same_line_pay_exactly_once()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var acc1 = await Fin.AccountantAsync(f, admin);
        var acc2 = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var (sub, _) = await Commercial.SupplierAsync(f, admin, "Thầu phụ song song", "SUBCONTRACTOR");
        var contract = await Fin.ContractAsync(admin, director, "SUBCONTRACT", project.Id, sub.PartnerId,
            [(boq.Items.Single(i => i.ItemNo == "A.2").Id, 10m, 1_000_000m)], 8m, 20m, 0m);
        var advance = await admin.OkAsync(admin.PostAsync<PayableDetail>($"/api/contracts/{contract.Id}/advance", new { }));
        var bank = await Fin.BankAsync(admin, 100_000_000m);
        var plan = await Fin.ApprovedPlanAsync(admin, director, advance.Id, advance.Amount, bank.Id);
        var line = plan.Lines.Single();

        // five simultaneous order requests: one order
        var orders = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            admin.PostAsync<PaymentOrderDto>($"/api/payment-plans/{plan.Id}/lines/{line.Id}/order", new { })));
        var made = Assert.Single(orders, o => o.Status == HttpStatusCode.Created || o.Status == HttpStatusCode.OK);
        Assert.All(orders.Where(o => o != made), o => Assert.Equal(HttpStatusCode.Conflict, o.Status));

        // two accountants confirm the same order at the same time with different bank references: one payment
        var confirms = await Task.WhenAll(
            acc1.PostAsync<PaymentOrderDto>($"/api/payment-orders/{made.Data!.Id}/confirm", new { bankReference = TestData.Unique("FT") }),
            acc2.PostAsync<PaymentOrderDto>($"/api/payment-orders/{made.Data!.Id}/confirm", new { bankReference = TestData.Unique("FT") }));
        Assert.Single(confirms, c => c.Status == HttpStatusCode.OK);
        Assert.Single(confirms, c => c.Status == HttpStatusCode.Conflict);
        advance = await admin.OkAsync(admin.GetAsync<PayableDetail>($"/api/payables/{advance.Id}"));
        Assert.Equal(("PAID", 2_000_000m), (advance.Status, advance.PaidAmount));
        Assert.Equal(98_000_000m, (await admin.OkAsync(admin.GetAsync<BankAccountDto>($"/api/bank-accounts/{bank.Id}"))).Balance);
        Assert.True((await Procurement.SummaryAsync(admin, project.Id)).PaymentReconciled);
    }

    [Fact]
    public async Task Investor_claim_is_certified_into_a_receivable_and_receipts_cannot_be_duplicated_or_exceed_it()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a2 = boq.Items.Single(i => i.ItemNo == "A.2");
        var contract = await Fin.ContractAsync(admin, director, "INVESTOR", project.Id, project.InvestorPartnerId, [(a2.Id, 20m, 1_500_000m)], 10m, 0m, 0m);
        var acc = await Fin.ApprovedAcceptanceAsync(admin, director, "INVESTOR", project.Id, contract.Id, a2.Id, 20m);
        Assert.Equal(30_000_000m, acc.TotalAmount);
        var summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal(30_000_000m, summary.IncurredRevenue);
        Assert.Equal(0m, summary.IncurredCost);

        var claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>("/api/payment-claims", new { contractId = contract.Id, acceptanceIds = new[] { acc.Id } }));
        Assert.Equal((30_000_000m, 3_000_000m, 33_000_000m), (claim.GrossAmount, claim.VatAmount, claim.NetAmount));
        // certifying needs an approved, submitted claim
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await accountant.PostAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}/certify", new { certifiedAmount = 33_000_000m })).Status);
        claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}/submit", null));
        await Commercial.ApproveAsync(director, claim.WorkflowInstanceId!.Value);
        claim = await admin.OkAsync(admin.GetAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}"));
        Assert.Equal("SUBMITTED", claim.Status); // sent to the investor – no receivable until the investor certifies
        Assert.Null(claim.ReceivableId);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}/certify", new { certifiedAmount = 33_000_001m })).Status);
        claim = await accountant.OkAsync(accountant.PostAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}/certify", new { certifiedAmount = 33_000_000m }));
        Assert.Equal(("CERTIFIED", 33_000_000m), (claim.Status, claim.DebtAmount));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await accountant.PostAsync<ClaimDetail>($"/api/payment-claims/{claim.Id}/certify", new { certifiedAmount = 33_000_000m })).Status);

        var bank = await Fin.BankAsync(admin, 0m);
        var rid = claim.ReceivableId!.Value;
        var r1 = TestData.Unique("CT");
        var rec = await accountant.OkAsync(accountant.PostAsync<ReceivableDetail>($"/api/receivables/{rid}/receipts", new { bankAccountId = bank.Id, amount = 20_000_000m, reference = r1 }));
        Assert.Equal(("PARTIALLY_RECEIVED", 13_000_000m), (rec.Status, rec.OpenAmount));
        Assert.Equal("DUPLICATE_BANK_REFERENCE", (await accountant.PostAsync<ReceivableDetail>($"/api/receivables/{rid}/receipts", new
        {
            bankAccountId = bank.Id, amount = 1_000_000m, reference = r1,
        })).Error!.Code);
        Assert.Equal("RECEIPT_EXCEEDS_OPEN", (await accountant.PostAsync<ReceivableDetail>($"/api/receivables/{rid}/receipts", new
        {
            bankAccountId = bank.Id, amount = 13_000_001m, reference = TestData.Unique("CT"),
        })).Error!.Code);
        rec = await accountant.OkAsync(accountant.PostAsync<ReceivableDetail>($"/api/receivables/{rid}/receipts", new { bankAccountId = bank.Id, amount = 13_000_000m, reference = TestData.Unique("CT") }));
        Assert.Equal(("RECEIVED", 0m, 2), (rec.Status, rec.OpenAmount, rec.Receipts.Count));
        Assert.Equal(33_000_000m, (await admin.OkAsync(admin.GetAsync<BankAccountDto>($"/api/bank-accounts/{bank.Id}"))).Balance);
        // a transaction linked to a receipt cannot be voided by hand
        var txn = (await admin.OkAsync(admin.GetAsync<PagedResult<BankTxnDto>>($"/api/bank-accounts/{bank.Id}/transactions"))).Items.First();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsync<BankTxnDto>($"/api/bank-accounts/{bank.Id}/transactions/{txn.Id}/void", new { reason = "x" })).Status);
        // opening balance is locked once the account has transactions
        var acct = await admin.OkAsync(admin.GetAsync<BankAccountDto>($"/api/bank-accounts/{bank.Id}"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PutAsync<BankAccountDto>($"/api/bank-accounts/{bank.Id}", new
        {
            acct.AccountCode, acct.BankName, acct.BankBranch, acct.AccountNo, acct.AccountName, acct.CurrencyCode, openingBalance = 1m, acct.OpeningDate,
            acct.MinimumBalance, acct.RowVersion,
        })).Status);

        summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal(33_000_000m, summary.SettledRevenue);
        var report = await admin.OkAsync(admin.GetAsync<CostReport>($"/api/projects/{project.Id}/cost-report"));
        Assert.Equal((30_000_000m, 33_000_000m), (report.RevenueIncurred, report.RevenueSettled));
    }
}

[Collection("api")]
public class BudgetAndInvoiceTests(ConbaseFactory f)
{
    [Fact]
    public async Task Approved_budget_becomes_the_project_budget_ap_invoices_are_capped_by_the_po_and_labour_imports_once()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);

        // ---- budget versions
        var cc = await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("CP"), costName = "Vật tư chính", costElement = "MATERIAL" }));
        var cc2 = await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("NC"), costName = "Nhân công", costElement = "LABOR" }));
        var budget = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/projects/{project.Id}/budgets", null));
        Assert.Equal(("ORIGINAL", 1), (budget.BudgetType, budget.VersionNo));
        Assert.Equal("BUDGET_DRAFT_EXISTS", (await admin.PostAsync<BudgetDetail>($"/api/projects/{project.Id}/budgets", null)).Error!.Code);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsync<BudgetDetail>($"/api/budgets/{budget.Id}/submit", null)).Status); // empty
        budget = await admin.OkAsync(admin.PutAsync<BudgetDetail>($"/api/budgets/{budget.Id}", new
        {
            lines = new object[]
            {
                new { costCodeId = cc.Id, description = "Thép, bê tông", amount = 8_000_000_000m },
                new { costCodeId = cc2.Id, description = "Nhân công trực tiếp", amount = 2_000_000_000m },
            },
            rowVersion = budget.RowVersion,
        }));
        Assert.Equal(10_000_000_000m, budget.TotalAmount);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<BudgetDetail>($"/api/budgets/{budget.Id}", new
        {
            lines = new object[] { new { costCodeId = cc.Id, amount = 1m }, new { costCodeId = cc.Id, amount = 2m } }, rowVersion = budget.RowVersion,
        })).Status); // same cost code twice
        budget = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/budgets/{budget.Id}/submit", null));
        await Commercial.ApproveAsync(director, budget.WorkflowInstanceId!.Value);
        budget = await admin.OkAsync(admin.GetAsync<BudgetDetail>($"/api/budgets/{budget.Id}"));
        Assert.Equal(("APPROVED", true), (budget.Status, budget.IsCurrent));
        var p = await admin.OkAsync(admin.GetAsync<ProjectDetail>($"/api/projects/{project.Id}"));
        Assert.Equal(10_000_000_000m, p.BudgetAmount);

        var revised = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/projects/{project.Id}/budgets", null));
        Assert.Equal(("REVISED", 2, 10_000_000_000m), (revised.BudgetType, revised.VersionNo, revised.TotalAmount));
        revised = await admin.OkAsync(admin.PutAsync<BudgetDetail>($"/api/budgets/{revised.Id}", new
        {
            lines = new object[] { new { costCodeId = cc.Id, amount = 9_000_000_000m }, new { costCodeId = cc2.Id, amount = 2_500_000_000m } },
            rowVersion = revised.RowVersion,
        }));
        revised = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/budgets/{revised.Id}/submit", null));
        await Commercial.ApproveAsync(director, revised.WorkflowInstanceId!.Value);
        var list = await admin.OkAsync(admin.GetAsync<List<BudgetListItem>>($"/api/projects/{project.Id}/budgets"));
        Assert.Equal(new[] { (2, true, "APPROVED"), (1, false, "SUPERSEDED") },
            list.OrderByDescending(b => b.VersionNo).Select(b => (b.VersionNo, b.IsCurrent, b.Status)).ToArray());
        Assert.Equal(11_500_000_000m, (await admin.OkAsync(admin.GetAsync<ProjectDetail>($"/api/projects/{project.Id}"))).BudgetAmount);

        // ---- AP invoices: against a PO they cannot exceed the PO subtotal; the same invoice number is recorded once
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC thép");
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép hóa đơn");
        var po = await Ops.ApprovedPoAsync(admin, director, project.Id, supplier.PartnerId, steel.Id, 10m, 1_000_000m);
        var invNo = TestData.Unique("HD");
        var inv = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = supplier.PartnerId, projectId = project.Id, poId = po.Id, invoiceSeries = "1C26TAA", invoiceNo = invNo, invoiceDate = "2026-03-01",
            subtotalAmount = 6_000_000m, vatAmount = 600_000m,
        }));
        Assert.Equal("DUPLICATE_INVOICE", (await admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = supplier.PartnerId, projectId = project.Id, poId = po.Id, invoiceSeries = "1C26TAA", invoiceNo = invNo, invoiceDate = "2026-03-02",
            subtotalAmount = 1m, vatAmount = 0m,
        })).Error!.Code);
        inv = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));
        Assert.Equal(("POSTED", 6_600_000m), (inv.Status, inv.TotalAmount));
        Assert.NotNull(inv.PayableId);
        Assert.Equal("INVOICE_EXCEEDS_PO", (await admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = supplier.PartnerId, projectId = project.Id, poId = po.Id, invoiceSeries = "1C26TAA", invoiceNo = TestData.Unique("HD"), invoiceDate = "2026-03-05",
            subtotalAmount = 4_000_001m, vatAmount = 400_000m,
        })).Error!.Code);
        var inv2 = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = supplier.PartnerId, projectId = project.Id, poId = po.Id, invoiceSeries = "1C26TAA", invoiceNo = TestData.Unique("HD"), invoiceDate = "2026-03-05",
            subtotalAmount = 4_000_000m, vatAmount = 400_000m,
        }));
        inv2 = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv2.Id}/cancel", new { reason = "Sai số tiền" }));
        Assert.Equal("CANCELLED", inv2.Status);
        // a PO invoice moves no cost (the receipt into stock did); an invoice without a PO is incurred cost
        var before = await Procurement.SummaryAsync(admin, project.Id);
        var direct = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = supplier.PartnerId, projectId = project.Id, invoiceNo = TestData.Unique("DV"), invoiceDate = "2026-03-10",
            subtotalAmount = 2_000_000m, vatAmount = 160_000m, description = "Thuê cẩu",
        }));
        await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{direct.Id}/post", null));
        var after = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal(before.IncurredCost + 2_000_000m, after.IncurredCost);

        // ---- labour cost from HrOnline: each batch once
        var year = 1950 + Random.Shared.Next(0, 49);
        var period = await admin.OkAsync(admin.PostAsync<Conbase.Application.Admin.FiscalPeriodDto>("/api/admin/fiscal-periods", new
        {
            periodCode = $"{year}-06", startDate = $"{year}-06-01", endDate = $"{year}-06-30",
        }));
        var batch = TestData.Unique("HRO");
        var labor = await admin.OkAsync(admin.PostAsync<List<LaborImportDto>>($"/api/projects/{project.Id}/labor-costs", new
        {
            fiscalPeriodId = period.Id, hrOnlineBatchRef = batch, employeeCount = 42, amount = 350_000_000m,
        }));
        Assert.Equal((batch, 350_000_000m), (labor.Single().HrOnlineBatchRef, labor.Single().Amount));
        Assert.Equal("LABOR_BATCH_EXISTS", (await admin.PostAsync<List<LaborImportDto>>($"/api/projects/{project.Id}/labor-costs", new
        {
            fiscalPeriodId = period.Id, hrOnlineBatchRef = batch, employeeCount = 42, amount = 350_000_000m,
        })).Error!.Code);
        Assert.Equal(after.IncurredCost + 350_000_000m, (await Procurement.SummaryAsync(admin, project.Id)).IncurredCost);

        // ---- cost report and forecast
        await admin.OkAsync(admin.PostAsync<List<ForecastDto>>($"/api/projects/{project.Id}/cost-forecasts", new { costCodeId = cc.Id, estimateToComplete = 7_000_000_000m, note = "Còn phần thân" }));
        var report = await admin.OkAsync(admin.GetAsync<CostReport>($"/api/projects/{project.Id}/cost-report"));
        Assert.Equal(11_500_000_000m, report.Budget);
        Assert.Equal(revised.Id, report.BudgetId);
        Assert.Equal(report.Incurred, (await Procurement.SummaryAsync(admin, project.Id)).IncurredCost);
        Assert.Contains(report.Lines, l => l.CostCodeId == cc.Id && l.Budget == 9_000_000_000m);
    }
}

[Collection("api")]
public class FinancePermissionTests(ConbaseFactory f)
{
    [Fact]
    public async Task Site_engineer_records_acceptance_but_cannot_reach_money_and_out_of_scope_users_get_404()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a1 = boq.Items.Single(i => i.ItemNo == "A.1");
        var engUser = await TestData.CreateUserAsync(f, admin, "eng", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var otherPm = await TestData.CreateUserAsync(f, admin, "pmx", [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var pm = await f.LoginAsync(otherPm.UserName, TestData.Password);

        // internal acceptance (no contract) checked against the approved BOQ quantity
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await eng.PostAsync<AcceptanceDetail>("/api/acceptances", new
        {
            acceptanceType = "WORK", projectId = project.Id, lines = new[] { new { boqItemId = a1.Id, quantity = 101m } },
        })).Status);
        var acc = await eng.OkAsync(eng.PostAsync<AcceptanceDetail>("/api/acceptances", new
        {
            acceptanceType = "WORK", projectId = project.Id, lines = new[] { new { boqItemId = a1.Id, quantity = 10m } },
        }));
        Assert.True(acc.IsInternal);
        Assert.Equal(0m, acc.TotalAmount);
        acc = await eng.OkAsync(eng.PostAsync<AcceptanceDetail>($"/api/acceptances/{acc.Id}/submit", null));

        // money is out of reach for the engineer, even through the API
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<PagedResult<PayableListItem>>("/api/payables")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<List<BankAccountDto>>("/api/bank-accounts")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<PlanDetail>("/api/payment-plans", new { weekDate = Fin.NextWeek() })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<ClaimDetail>("/api/payment-claims", new { contractId = 1, acceptanceIds = new[] { acc.Id } })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<AcceptanceDetail>($"/api/acceptances/{acc.Id}/revoke", new { reason = "x" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<object>("/api/finance/fiscal-periods")).Status);
        // finance lookups are open to the accountant, who has no admin / estimating rights (closing periods: template 18/12/2026 gives core.period.manage)
        var accountant = await Fin.AccountantAsync(f, admin);
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.GetAsync<object>("/api/admin/roles")).Status);
        await accountant.OkAsync(accountant.GetAsync<List<Conbase.Application.Admin.FiscalPeriodDto>>("/api/finance/fiscal-periods"));
        await accountant.OkAsync(accountant.GetAsync<List<CostCodeDto>>("/api/finance/cost-codes"));

        // a PM of other projects cannot see this project's acceptance
        Assert.Equal(HttpStatusCode.NotFound, (await pm.GetAsync<AcceptanceDetail>($"/api/acceptances/{acc.Id}")).Status);
        var pmList = await pm.OkAsync(pm.GetAsync<PagedResult<AcceptanceListItem>>("/api/acceptances?pageSize=200"));
        Assert.DoesNotContain(pmList.Items, a => a.Id == acc.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await pm.GetAsync<CostReport>($"/api/projects/{project.Id}/cost-report")).Status);

        // approval and revocation: the internal acceptance carries no money, revocation needs a reason
        await Commercial.ApproveAsync(director, acc.WorkflowInstanceId!.Value);
        Assert.Equal(HttpStatusCode.BadRequest, (await director.PostAsync<AcceptanceDetail>($"/api/acceptances/{acc.Id}/revoke", new { reason = "" })).Status);
        acc = await director.OkAsync(director.PostAsync<AcceptanceDetail>($"/api/acceptances/{acc.Id}/revoke", new { reason = "Đo đạc lại" }));
        Assert.Equal("CANCELLED", acc.Status);
    }
}

/// <summary>Module views of payment claims: filter by contract type (subcontractors only, investor only…).</summary>
[Collection("api")]
public class ClaimViewFilterTests(ConbaseFactory f)
{
    private sealed record Row(long Id, string Direction, long ContractId);
    private sealed record Page(List<Row> Items, long TotalCount);

    [Fact]
    public async Task Claims_filter_by_contract_type_and_reject_unknown_values()
    {
        var admin = await f.LoginAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync<Page>("/api/payment-claims?contractType=ANYTHING")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync<Page>("/api/payment-claims?direction=REVENUE")).Status);
        var sub = await admin.OkAsync(admin.GetAsync<Page>("/api/payment-claims?contractType=SUBCONTRACT&pageSize=100"));
        Assert.All(sub.Items, r => Assert.Equal("PAYABLE", r.Direction));
        var inv = await admin.OkAsync(admin.GetAsync<Page>("/api/payment-claims?contractType=INVESTOR&pageSize=100"));
        Assert.All(inv.Items, r => Assert.Equal("RECEIVABLE", r.Direction));
        await using var db = f.OpenDb();
        var subInDb = await db.ExecuteScalarAsync<long>("""
            SELECT COUNT_BIG(*) FROM acp.PaymentClaim pc JOIN ctr.Contract c ON c.Id = pc.ContractId
            WHERE pc.IsDeleted = 0 AND c.ContractType = N'SUBCONTRACT' AND pc.TenantId = (SELECT Id FROM core.Tenant WHERE TenantCode = N'T1')
            """);
        Assert.True(sub.TotalCount <= subInDb);
    }
}
