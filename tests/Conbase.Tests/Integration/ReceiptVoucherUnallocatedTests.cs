using System.Net;
using Conbase.Application.Finance;
using Conbase.Application.Purchasing;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Receipt vouchers, part 2: money received before the payer is identified or above what is owed stays unallocated on the voucher, is allocated later
/// (payer assigned once) or paid back with its own OUT transaction; cancelling reverses all of it. Cash funds take receipts without a bank reference.
/// </summary>
[Collection("api")]
public class ReceiptVoucherUnallocatedTests(ConbaseFactory f)
{
    private const string Url = "/api/receipt-vouchers";
    private static readonly string Today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");

    private static async Task<long> SaleAsync(ApiClient accountant, long projectId, long customerId, decimal subtotal)
    {
        var inv = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>("/api/ar-invoices", new
        {
            projectId, partnerId = customerId, contractId = (long?)null, paymentClaimId = (long?)null, invoiceSeries = "1C26TUA",
            invoiceNo = TestData.Unique("UA"), invoiceDate = Today, subtotalAmount = subtotal, vatAmount = 0m, description = "Bán vật tư thừa",
        }));
        inv = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"/api/ar-invoices/{inv.Id}/post", null));
        return inv.ReceivableId!.Value;
    }

    private static object Lines(params (long ReceivableId, decimal Amount)[] lines) => lines.Select(l => new { receivableId = l.ReceivableId, amount = l.Amount }).ToArray();
    private static async Task<decimal> ReceivedAsync(ApiClient api, long id) => (await api.OkAsync(api.GetAsync<ReceivableDetail>($"/api/receivables/{id}"))).ReceivedAmount;
    private static async Task<decimal> BalanceAsync(ApiClient api, long bankId) => (await api.OkAsync(api.GetAsync<BankAccountDto>($"/api/bank-accounts/{bankId}"))).Balance;

    [Fact]
    public async Task Unidentified_money_is_allocated_later_overpayment_is_refunded_and_cancelling_reverses_everything()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var p1 = await Fin.ActiveProjectAsync(f, admin, director);
        var p2 = await Fin.ActiveProjectAsync(f, admin, director);
        var customer = await TestData.CreateInvestorAsync(admin);
        var other = await TestData.CreateInvestorAsync(admin);
        var r1 = await SaleAsync(accountant, p1.Id, customer.Id, 3_000_000m);
        var r2 = await SaleAsync(accountant, p2.Id, customer.Id, 2_000_000m);
        var r3 = await SaleAsync(accountant, p1.Id, customer.Id, 6_000_000m);
        var foreign = await SaleAsync(accountant, p1.Id, other.Id, 1_000_000m);
        var bank = await Fin.BankAsync(admin, 0m);

        // ---- validation of the new shapes
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ReceiptVoucherDetail>(Url, new  // no lines and no amount
            { partnerId = (long?)null, bankAccountId = bank.Id, bankReference = TestData.Unique("FT"), allocations = Array.Empty<object>() })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ReceiptVoucherDetail>(Url, new  // lines need the payer
            { partnerId = (long?)null, bankAccountId = bank.Id, bankReference = TestData.Unique("FT"), allocations = Lines((r1, 1_000m)) })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ReceiptVoucherDetail>(Url, new  // amount below the lines
            { partnerId = customer.Id, bankAccountId = bank.Id, bankReference = TestData.Unique("FT"), amount = 500m, allocations = Lines((r1, 1_000m)) })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ReceiptVoucherDetail>(Url, new  // fractional amount
            { partnerId = (long?)null, bankAccountId = bank.Id, bankReference = TestData.Unique("FT"), amount = 10.5m })).Status);

        // ---- 10,000,000 arrives, payer not identified yet: bank balance right away, nothing settled
        var v = await accountant.OkAsync(accountant.PostAsync<ReceiptVoucherDetail>(Url, new
        {
            partnerId = (long?)null, bankAccountId = bank.Id, receiptDate = Today, bankReference = TestData.Unique("FT"), amount = 10_000_000m,
            description = "Tiền về chưa rõ người chuyển",
        }));
        Assert.Equal(((long?)null, 10_000_000m, 0, 10_000_000m), (v.PartnerId, v.Amount, v.Allocations.Count, v.Unallocated));
        Assert.Equal(10_000_000m, await BalanceAsync(admin, bank.Id));
        var waiting = await accountant.OkAsync(accountant.GetAsync<PagedResult<ReceiptVoucherListItem>>($"{Url}?unallocated=true&bankAccountId={bank.Id}"));
        Assert.Equal((v.Id, 10_000_000m, (string?)null), (waiting.Items.Single().Id, waiting.Items.Single().Unallocated, waiting.Items.Single().PartnerName));
        var sum = await accountant.OkAsync(accountant.GetAsync<ReceiptVoucherSummary>($"{Url}/summary?bankAccountId={bank.Id}"));
        Assert.Equal((1, 10_000_000m), (sum.UnallocatedCount, sum.UnallocatedAmount));

        // ---- identified as the customer's payment: allocate 3,000,000 (p1) + 2,000,000 (p2)
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/allocate",
            new { partnerId = (long?)null, allocations = Lines((r1, 1_000m)) })).Status);                                         // payer still unknown
        Assert.Equal("RECEIVABLE_OTHER_PARTNER", (await accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/allocate",
            new { partnerId = customer.Id, allocations = Lines((foreign, 1_000m)) })).Error!.Code);
        v = await accountant.OkAsync(accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/allocate",
            new { partnerId = customer.Id, allocations = Lines((r1, 3_000_000m), (r2, 2_000_000m)) }));
        Assert.Equal((customer.Id, 2, 5_000_000m), (v.PartnerId!.Value, v.Allocations.Count, v.Unallocated));
        Assert.All(v.Allocations, a => Assert.NotNull(a.AllocatedByName));
        Assert.Equal((3_000_000m, 2_000_000m), (await ReceivedAsync(accountant, r1), await ReceivedAsync(accountant, r2)));
        var ledger = await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{p2.Id}/ledger?sourceType=RECEIPT_VOUCHER"));
        Assert.Equal(2_000_000m, ledger.Items.Sum(e => e.Amount));

        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/allocate",
            new { partnerId = other.Id, allocations = Lines((foreign, 1_000m)) })).Status);                                       // payer already set
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/allocate",
            new { partnerId = (long?)null, allocations = Lines((r1, 0m)) })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/allocate",
            new { partnerId = (long?)null, allocations = Lines((r2, 1_000m)) })).Status);                                         // already allocated in this voucher
        Assert.Equal("ALLOCATION_EXCEEDS_UNALLOCATED", (await accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/allocate",
            new { partnerId = (long?)null, allocations = Lines((r3, 6_000_000m)) })).Error!.Code);

        // ---- the customer paid 1,000,000 too much: pay it back
        Assert.Equal("REFUND_EXCEEDS_UNALLOCATED", (await accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/refund",
            new { amount = 5_000_001m, refundDate = Today })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/refund",
            new { amount = 1_000m, refundDate = "2020-01-01" })).Status);                                                         // before the receipt
        var refundRef = TestData.Unique("HT");
        v = await accountant.OkAsync(accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/refund",
            new { amount = 1_000_000m, refundDate = Today, reference = refundRef, description = "Trả lại tiền chuyển thừa" }));
        Assert.Equal((4_000_000m, 1_000_000m, 1), (v.Unallocated, v.Refunded, v.Refunds.Count));
        Assert.Equal(9_000_000m, await BalanceAsync(admin, bank.Id));
        var txns = (await admin.OkAsync(admin.GetAsync<PagedResult<BankTxnDto>>($"/api/bank-accounts/{bank.Id}/transactions"))).Items;
        var refundTxn = txns.Single(t => t.Direction == "OUT");
        Assert.Equal((v.Id, v.VoucherNo, refundRef), (refundTxn.RefundVoucherId!.Value, refundTxn.RefundVoucherNo!, refundTxn.Reference!));
        Assert.Equal("TXN_LINKED", (await admin.PostAsync<bool>($"/api/bank-accounts/{bank.Id}/transactions/{refundTxn.Id}/void", new { reason = "x" })).Error!.Code);

        // the rest settles r3 partly
        v = await accountant.OkAsync(accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/allocate",
            new { partnerId = customer.Id, allocations = Lines((r3, 4_000_000m)) }));
        Assert.Equal(0m, v.Unallocated);
        Assert.Equal("REFUND_EXCEEDS_UNALLOCATED", (await accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/refund", new { amount = 1m })).Error!.Code);

        // ---- cancel: receipts, refund and postings all reversed
        v = await accountant.OkAsync(accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/cancel", new { reason = "Ghi nhầm tài khoản" }));
        Assert.Equal(("CANCELLED", 0m), (v.Status, v.Unallocated));
        Assert.Equal(0m, await BalanceAsync(admin, bank.Id));
        Assert.Equal((0m, 0m, 0m), (await ReceivedAsync(accountant, r1), await ReceivedAsync(accountant, r2), await ReceivedAsync(accountant, r3)));
        txns = (await admin.OkAsync(admin.GetAsync<PagedResult<BankTxnDto>>($"/api/bank-accounts/{bank.Id}/transactions"))).Items;
        Assert.All(txns, t => Assert.Equal("VOID", t.Status));
        ledger = await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{p1.Id}/ledger?sourceType=RECEIPT_VOUCHER"));
        Assert.Equal(0m, ledger.Items.Sum(e => e.Amount));
        Assert.Equal("INVALID_STATUS", (await accountant.PostAsync<ReceiptVoucherDetail>($"{Url}/{v.Id}/allocate",
            new { partnerId = (long?)null, allocations = Lines((r1, 1_000m)) })).Error!.Code);
    }

    [Fact]
    public async Task Cash_fund_takes_receipts_without_bank_reference_and_keeps_its_type_once_used()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var customer = await TestData.CreateInvestorAsync(admin);
        var r = await SaleAsync(accountant, project.Id, customer.Id, 2_000_000m);
        var code = TestData.Unique("QTM");
        var cash = await admin.OkAsync(admin.PostAsync<BankAccountDto>("/api/bank-accounts", new
        {
            accountType = "CASH", accountCode = code, accountName = "Quỹ tiền mặt văn phòng", currencyCode = "VND", openingBalance = 0m,
            openingDate = "2026-01-01", minimumBalance = 0m,
        }));
        Assert.Equal(("CASH", "Tiền mặt", code.ToUpperInvariant()), (cash.AccountType, cash.BankName, cash.AccountNo));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<BankAccountDto>("/api/bank-accounts", new   // a bank account still needs its bank
        {
            accountType = "BANK", accountCode = TestData.Unique("TK"), accountName = "x", currencyCode = "VND", openingBalance = 0m, openingDate = "2026-01-01", minimumBalance = 0m,
        })).Status);
        var bank = await Fin.BankAsync(admin, 0m);
        Assert.Equal("BANK", bank.AccountType);

        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ReceiptVoucherDetail>(Url, new   // bank receipts need the statement reference
            { partnerId = customer.Id, bankAccountId = bank.Id, allocations = Lines((r, 500_000m)) })).Status);
        var v = await accountant.OkAsync(accountant.PostAsync<ReceiptVoucherDetail>(Url, new
            { partnerId = customer.Id, bankAccountId = cash.Id, receiptDate = Today, allocations = Lines((r, 500_000m)), description = "Khách nộp tiền mặt" }));
        Assert.Equal(("CASH", v.VoucherNo, 500_000m), (v.AccountType, v.BankReference, await BalanceAsync(admin, cash.Id)));

        // once used, the type cannot change
        cash = await admin.OkAsync(admin.GetAsync<BankAccountDto>($"/api/bank-accounts/{cash.Id}"));
        Assert.Equal("BANK_ACCOUNT_IN_USE", (await admin.PutAsync<BankAccountDto>($"/api/bank-accounts/{cash.Id}", new
        {
            accountType = "BANK", accountCode = cash.AccountCode, bankName = "Vietcombank", accountNo = TestData.Unique("0071"), accountName = cash.AccountName,
            currencyCode = "VND", openingBalance = 0m, openingDate = "2026-01-01", minimumBalance = 0m, rowVersion = cash.RowVersion,
        })).Error!.Code);
    }
}
