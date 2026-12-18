using System.Net;
using Conbase.Application.Finance;
using Conbase.Application.Purchasing;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Receipt vouchers: one bank receipt split over several receivables of one partner (several projects), validated against what is open, posted as
/// one bank transaction and one SETTLED revenue line per receivable; cancelling reverses everything exactly. Concurrent vouchers never over-receive,
/// a receivable's receipt button goes through the same path, and visibility needs every project of the voucher in scope.
/// </summary>
[Collection("api")]
public class ReceiptVoucherTests(ConbaseFactory f)
{
    private const string Url = "/api/receipt-vouchers";
    private static readonly string Today = Conbase.Infrastructure.Services.SystemClock.BusinessDate(DateTime.UtcNow).ToString("yyyy-MM-dd");
    private static readonly string Tomorrow = Conbase.Infrastructure.Services.SystemClock.BusinessDate(DateTime.UtcNow).AddDays(1).ToString("yyyy-MM-dd");

    private static object Voucher(long partnerId, long bankId, string reference, params (long ReceivableId, decimal Amount)[] lines) =>
        new { partnerId, bankAccountId = bankId, receiptDate = Today, bankReference = reference, description = "Khách chuyển khoản",
              allocations = lines.Select(l => new { receivableId = l.ReceivableId, amount = l.Amount }).ToArray() };

    /// <summary>A posted other-sale invoice: returns its receivable id.</summary>
    private static async Task<long> SaleAsync(ApiClient accountant, long projectId, long customerId, decimal subtotal)
    {
        var inv = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>("/api/ar-invoices", new
        {
            projectId, partnerId = customerId, contractId = (long?)null, paymentClaimId = (long?)null, invoiceSeries = "1C26TRV",
            invoiceNo = TestData.Unique("PT"), invoiceDate = Today, subtotalAmount = subtotal, vatAmount = 0m, description = "Bán phế liệu",
        }));
        inv = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"/api/ar-invoices/{inv.Id}/post", null));
        return inv.ReceivableId!.Value;
    }

    private static async Task<ReceivableDetail> ReceivableAsync(ApiClient api, long id) => await api.OkAsync(api.GetAsync<ReceivableDetail>($"/api/receivables/{id}"));
    private static async Task<decimal> BalanceAsync(ApiClient api, long bankId) => (await api.OkAsync(api.GetAsync<BankAccountDto>($"/api/bank-accounts/{bankId}"))).Balance;

    [Fact]
    public async Task One_receipt_settles_several_receivables_and_cancelling_it_reverses_receivables_bank_and_ledger()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var p1 = await Fin.ActiveProjectAsync(f, admin, director);
        var p2 = await Fin.ActiveProjectAsync(f, admin, director);
        var customer = await TestData.CreateInvestorAsync(admin);
        var otherCustomer = await TestData.CreateInvestorAsync(admin);
        var settled1 = (await Procurement.SummaryAsync(admin, p1.Id)).SettledRevenue;
        var settled2 = (await Procurement.SummaryAsync(admin, p2.Id)).SettledRevenue;
        var r1 = await SaleAsync(accountant, p1.Id, customer.Id, 5_000_000m);
        var r2 = await SaleAsync(accountant, p1.Id, customer.Id, 2_000_000m);
        var r3 = await SaleAsync(accountant, p2.Id, customer.Id, 1_000_000m);
        var foreign = await SaleAsync(accountant, p1.Id, otherCustomer.Id, 1_000_000m);
        var bank = await Fin.BankAsync(admin, 0m);

        // ---- validation
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ReceiptVoucherDetail>(Url, Voucher(customer.Id, bank.Id, TestData.Unique("CT")))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ReceiptVoucherDetail>(Url, Voucher(customer.Id, bank.Id, TestData.Unique("CT"), (r1, 1_000.5m)))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ReceiptVoucherDetail>(Url,
            Voucher(customer.Id, bank.Id, TestData.Unique("CT"), (r1, 1_000m), (r1, 2_000m)))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ReceiptVoucherDetail>(Url, Voucher(customer.Id, bank.Id, "", (r1, 1_000m)))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ReceiptVoucherDetail>(Url, new
        {
            partnerId = customer.Id, bankAccountId = bank.Id, receiptDate = Tomorrow, bankReference = TestData.Unique("CT"),
            allocations = new[] { new { receivableId = r1, amount = 1_000m } },
        })).Status);
        Assert.Equal("RECEIPT_EXCEEDS_OPEN", (await accountant.PostAsync<ReceiptVoucherDetail>(Url,
            Voucher(customer.Id, bank.Id, TestData.Unique("CT"), (r1, 5_000_001m)))).Error!.Code);
        Assert.Equal("RECEIVABLE_OTHER_PARTNER", (await accountant.PostAsync<ReceiptVoucherDetail>(Url,
            Voucher(customer.Id, bank.Id, TestData.Unique("CT"), (r1, 1_000m), (foreign, 1_000m)))).Error!.Code);
        Assert.Equal(0m, (await ReceivableAsync(accountant, r1)).ReceivedAmount); // nothing half-recorded

        // ---- one transfer of 6,000,000 split over three receivables in two projects
        var reference = TestData.Unique("FT");
        var v = await accountant.OkAsync(accountant.PostAsync<ReceiptVoucherDetail>(Url, Voucher(customer.Id, bank.Id, reference, (r1, 3_000_000m), (r2, 2_000_000m), (r3, 1_000_000m))));
        Assert.Equal(("POSTED", 6_000_000m, 3, true), (v.Status, v.Amount, v.Allocations.Count, v.CanManage));
        Assert.StartsWith("PT-", v.VoucherNo);
        Assert.NotNull(v.BankTransactionId);
        Assert.Equal(("PARTIALLY_RECEIVED", 2_000_000m), ((await ReceivableAsync(accountant, r1)).Status, (await ReceivableAsync(accountant, r1)).OpenAmount));
        Assert.Equal("RECEIVED", (await ReceivableAsync(accountant, r2)).Status);
        var receipt = (await ReceivableAsync(accountant, r1)).Receipts.Single();
        Assert.Equal((3_000_000m, v.VoucherNo, reference, "POSTED"), (receipt.Amount, receipt.VoucherNo!, receipt.Reference!, receipt.Status));
        Assert.Equal(6_000_000m, await BalanceAsync(admin, bank.Id));
        Assert.Equal(settled1 + 5_000_000m, (await Procurement.SummaryAsync(admin, p1.Id)).SettledRevenue);
        Assert.Equal(settled2 + 1_000_000m, (await Procurement.SummaryAsync(admin, p2.Id)).SettledRevenue);
        var ledger = await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{p1.Id}/ledger?sourceType=RECEIPT_VOUCHER"));
        Assert.Equal(2, ledger.Items.Count);
        Assert.All(ledger.Items, e => Assert.StartsWith(v.VoucherNo + " / ", e.SourceNo));

        // the bank transaction is the voucher's: same reference refused, manual void refused
        Assert.Equal("DUPLICATE_BANK_REFERENCE", (await accountant.PostAsync<ReceiptVoucherDetail>(Url, Voucher(customer.Id, bank.Id, reference, (r1, 1_000m)))).Error!.Code);
        var txn = (await admin.OkAsync(admin.GetAsync<PagedResult<BankTxnDto>>($"/api/bank-accounts/{bank.Id}/transactions"))).Items.Single();
        Assert.Equal((v.Id, v.VoucherNo, 6_000_000m), (txn.ReceiptVoucherId!.Value, txn.ReceiptVoucherNo!, txn.Amount));
        Assert.Equal("TXN_LINKED", (await admin.PostAsync<BankTxnDto>($"/api/bank-accounts/{bank.Id}/transactions/{txn.Id}/void", new { reason = "x" })).Error!.Code);
        // the AR invoice of a receivable with money received cannot be cancelled
        var inv2 = (await ReceivableAsync(accountant, r2)).ArInvoiceId!.Value;
        Assert.Equal("RECEIVABLE_IN_USE", (await accountant.PostAsync<ArInvoiceDetail>($"/api/ar-invoices/{inv2}/cancel", new { reason = "x" })).Error!.Code);

        // ---- list, filters, summary
        var list = await accountant.OkAsync(accountant.GetAsync<PagedResult<ReceiptVoucherListItem>>($"{Url}?partnerId={customer.Id}"));
        var item = list.Items.Single();
        Assert.Equal((3, 6_000_000m), (item.Allocations, item.Amount));
        Assert.Contains(p1.ProjectCode, item.Projects);
        Assert.Contains(p2.ProjectCode, item.Projects);
        Assert.Single((await accountant.OkAsync(accountant.GetAsync<PagedResult<ReceiptVoucherListItem>>($"{Url}?receivableId={r3}"))).Items);
        Assert.Single((await accountant.OkAsync(accountant.GetAsync<PagedResult<ReceiptVoucherListItem>>($"{Url}?projectId={p2.Id}"))).Items);
        var summary = await accountant.OkAsync(accountant.GetAsync<ReceiptVoucherSummary>($"{Url}/summary?partnerId={customer.Id}"));
        Assert.Equal((1, 6_000_000m, 0, 2_000_000m), (summary.Posted, summary.PostedAmount, summary.Cancelled, summary.OpenReceivables));

        // ---- cancel: needs a reason; refused while the money has already left the account
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/cancel", new { reason = " " })).Status);
        var outTxn = await admin.OkAsync(admin.PostAsync<BankTxnDto>($"/api/bank-accounts/{bank.Id}/transactions", new
        {
            txnDate = Today, direction = "OUT", amount = 5_000_000m, description = "Chuyển tiền nội bộ", reference = TestData.Unique("NB"),
        }));
        Assert.Equal("INSUFFICIENT_BALANCE", (await accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/cancel", new { reason = "Ghi nhầm khách" })).Error!.Code);
        await admin.OkAsync(admin.PostAsync<bool>($"/api/bank-accounts/{bank.Id}/transactions/{outTxn.Id}/void", new { reason = "Nhập nhầm" }));

        v = await accountant.OkAsync(accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/cancel", new { reason = "Ghi nhầm khách" }));
        Assert.Equal(("CANCELLED", "Ghi nhầm khách", false), (v.Status, v.CancelReason, v.CancelledAt is null));
        Assert.Equal(("OPEN", 0m), ((await ReceivableAsync(accountant, r1)).Status, (await ReceivableAsync(accountant, r1)).ReceivedAmount));
        Assert.Equal("OPEN", (await ReceivableAsync(accountant, r2)).Status);
        Assert.Equal("VOID", (await ReceivableAsync(accountant, r1)).Receipts.Single().Status);
        Assert.Equal(0m, await BalanceAsync(admin, bank.Id));
        Assert.Equal(settled1, (await Procurement.SummaryAsync(admin, p1.Id)).SettledRevenue);
        Assert.Equal(settled2, (await Procurement.SummaryAsync(admin, p2.Id)).SettledRevenue);
        Assert.Equal("INVALID_STATUS", (await accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/cancel", new { reason = "x" })).Error!.Code);
        // the invoice is free again and the bank reference of a cancelled voucher stays used
        await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"/api/ar-invoices/{inv2}/cancel", new { reason = "Khách trả lại hàng" }));
        Assert.Equal("DUPLICATE_BANK_REFERENCE", (await accountant.PostAsync<ReceiptVoucherDetail>(Url, Voucher(customer.Id, bank.Id, reference, (r1, 1_000m)))).Error!.Code);

        // ---- the receivable's own receipt button records a one-line voucher with a new number
        var rec = await accountant.OkAsync(accountant.PostAsync<ReceivableDetail>($"/api/receivables/{r1}/receipts", new
        {
            bankAccountId = bank.Id, amount = 5_000_000m, reference = TestData.Unique("CT"),
        }));
        Assert.Equal(("RECEIVED", 2), (rec.Status, rec.Receipts.Count));
        var oneLine = rec.Receipts.Single(x => x.Status == "POSTED");
        Assert.NotEqual(v.VoucherNo, oneLine.VoucherNo);
        var detail = await accountant.OkAsync(accountant.GetAsync<ReceiptVoucherDetail>($"{Url}/{oneLine.VoucherId}"));
        Assert.Equal((5_000_000m, r1), (detail.Amount, detail.Allocations.Single().ReceivableId));
        Assert.Equal("RECEIVABLE_CLOSED", (await accountant.PostAsync<ReceivableDetail>($"/api/receivables/{r1}/receipts", new
        {
            bankAccountId = bank.Id, amount = 1m, reference = TestData.Unique("CT"),
        })).Error!.Code);
    }

    [Fact]
    public async Task Concurrent_receipts_never_over_receive_recovered_advances_stay_received_and_visibility_follows_every_project()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var p1 = await Fin.ActiveProjectAsync(f, admin, director);
        var p2 = await Fin.ActiveProjectAsync(f, admin, director);
        var customer = await TestData.CreateInvestorAsync(admin);
        var r1 = await SaleAsync(accountant, p1.Id, customer.Id, 4_000_000m);
        var r2 = await SaleAsync(accountant, p2.Id, customer.Id, 1_000_000m);
        var bank = await Fin.BankAsync(admin, 0m);

        // ---- two vouchers for the whole open amount at the same time: exactly one is recorded
        var both = await Task.WhenAll(
            accountant.PostAsync<ReceiptVoucherDetail>(Url, Voucher(customer.Id, bank.Id, TestData.Unique("A"), (r1, 4_000_000m))),
            accountant.PostAsync<ReceiptVoucherDetail>(Url, Voucher(customer.Id, bank.Id, TestData.Unique("B"), (r1, 4_000_000m))));
        Assert.Single(both, x => x.Status == HttpStatusCode.Created);
        Assert.Single(both, x => x.Error?.Code is "RECEIPT_EXCEEDS_OPEN" or "RECEIVABLE_CLOSED");
        Assert.Equal((4_000_000m, "RECEIVED"), ((await ReceivableAsync(accountant, r1)).ReceivedAmount, (await ReceivableAsync(accountant, r1)).Status));
        Assert.Equal(4_000_000m, await BalanceAsync(admin, bank.Id));

        // ---- scope: an accountant of project 2 only sees the voucher that settles project 2 alone, not the one that also settles project 1
        var single = both.Single(x => x.Status == HttpStatusCode.Created).Data!;
        var r1b = await SaleAsync(accountant, p1.Id, customer.Id, 1_000_000m);
        var own = await accountant.OkAsync(accountant.PostAsync<ReceiptVoucherDetail>(Url, Voucher(customer.Id, bank.Id, TestData.Unique("O"), (r2, 500_000m))));
        var mixed = await accountant.OkAsync(accountant.PostAsync<ReceiptVoucherDetail>(Url,
            Voucher(customer.Id, bank.Id, TestData.Unique("M"), (r1b, 500_000m), (r2, 500_000m))));
        var scopedUser = await TestData.CreateUserAsync(f, admin, "rvscope", [("ACCOUNTANT", "PROJECT", p2.Id)]);
        var scoped = await f.LoginAsync(scopedUser.UserName, TestData.Password);
        var seen = (await scoped.OkAsync(scoped.GetAsync<PagedResult<ReceiptVoucherListItem>>($"{Url}?partnerId={customer.Id}"))).Items;
        Assert.Equal(own.Id, seen.Single().Id);
        Assert.Equal(HttpStatusCode.NotFound, (await scoped.GetAsync<ReceiptVoucherDetail>($"{Url}/{single.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await scoped.GetAsync<ReceiptVoucherDetail>($"{Url}/{mixed.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await scoped.PostAsync<ReceiptVoucherDetail>($"{Url}/{mixed.Id}/cancel", new { reason = "x" })).Status);
        Assert.Contains((await scoped.PostAsync<ReceiptVoucherDetail>(Url, Voucher(customer.Id, bank.Id, TestData.Unique("S"), (r1b, 1m)))).Status,
            new[] { HttpStatusCode.NotFound, HttpStatusCode.Forbidden });
        Assert.True((await scoped.OkAsync(scoped.GetAsync<ReceiptVoucherDetail>($"{Url}/{own.Id}"))).CanManage);
        Assert.Equal(500_000m, (await scoped.OkAsync(scoped.GetAsync<ReceiptVoucherSummary>($"{Url}/summary?partnerId={customer.Id}"))).PostedAmount);

        // ---- read-only user
        var viewerUser = await TestData.CreateUserAsync(f, admin, "rvview", [("VIEWER", "COMPANY", null)]);
        var viewer = await f.LoginAsync(viewerUser.UserName, TestData.Password);
        Assert.False((await viewer.OkAsync(viewer.GetAsync<ReceiptVoucherDetail>($"{Url}/{single.Id}"))).CanManage);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<ReceiptVoucherDetail>(Url, Voucher(customer.Id, bank.Id, TestData.Unique("V"), (r2, 1m)))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<ReceiptVoucherDetail>($"{Url}/{single.Id}/cancel", new { reason = "x" })).Status);

        // ---- an investor advance received and then recovered by a claim: its receipt can no longer be cancelled
        var boq = await Procurement.ApprovedBoqAsync(admin, director, p1.Id);
        var a2 = boq.Items.Single(i => i.ItemNo == "A.2");
        var contract = await Fin.ContractAsync(admin, director, "INVESTOR", p1.Id, p1.InvestorPartnerId, [(a2.Id, 20m, 1_500_000m)], 10m, 20m, 0m);
        var advance = await accountant.OkAsync(accountant.PostAsync<ReceivableDetail>($"/api/contracts/{contract.Id}/advance", new { }));
        Assert.Equal(6_000_000m, advance.Amount);
        var av = await accountant.OkAsync(accountant.PostAsync<ReceiptVoucherDetail>(Url,
            Voucher(p1.InvestorPartnerId, bank.Id, TestData.Unique("TU"), (advance.Id, 6_000_000m))));
        var acc = await Fin.ApprovedAcceptanceAsync(admin, director, "INVESTOR", p1.Id, contract.Id, a2.Id, 10m);
        var claim = await admin.OkAsync(admin.PostAsync<ClaimDetail>("/api/payment-claims", new { contractId = contract.Id, acceptanceIds = new[] { acc.Id } }));
        Assert.Equal(3_000_000m, claim.AdvanceRecovery);
        Assert.Equal("ADVANCE_ALREADY_RECOVERED", (await accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{av.Id}/cancel", new { reason = "Nhầm" })).Error!.Code);
        Assert.Equal(6_000_000m, (await ReceivableAsync(accountant, advance.Id)).ReceivedAmount);
    }
}
