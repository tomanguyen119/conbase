using System.Net;
using System.Text;
using Conbase.Application.Finance;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Other receipt / payment vouchers (V042): money in / out that settles no receivable or payable, and transfers between own accounts. Each voucher has
/// its own number and its transaction(s); balances move exactly once, a cancelled voucher gives the money back, and an account never goes negative.
/// </summary>
[Collection("api")]
public class CashVoucherTests(ConbaseFactory f)
{
    private const string Url = "/api/cash-vouchers";
    private static readonly DateOnly TodayDate = Conbase.Infrastructure.Services.SystemClock.BusinessDate(DateTime.UtcNow);
    private static readonly string Today = TodayDate.ToString("yyyy-MM-dd");

    private static async Task<decimal> BalanceAsync(ApiClient api, long id) =>
        (await api.OkAsync(api.GetAsync<BankAccountDto>($"/api/bank-accounts/{id}"))).Balance;

    private static Task<BankAccountDto> CashFundAsync(ApiClient api) =>
        api.OkAsync(api.PostAsync<BankAccountDto>("/api/bank-accounts", new
        {
            accountType = "CASH", accountCode = TestData.Unique("QTM"), accountName = "Quỹ tiền mặt", currencyCode = "VND", openingBalance = 0m,
            openingDate = "2026-01-01", minimumBalance = 0m,
        }));

    private static object Voucher(string direction, string category, long bankId, decimal amount, string description = "Nội dung", long? targetId = null,
        string? reference = null, string? person = null, long? partnerId = null, string? date = null, long? statementLineId = null) => new
    {
        direction, category, bankAccountId = bankId, targetAccountId = targetId, voucherDate = date ?? Today, amount, partnerId, personName = person,
        reference, description, originalDocs = (string?)null, statementLineId,
    };

    [Fact]
    public async Task Vouchers_move_money_once_and_cancelling_gives_it_back()
    {
        var admin = await f.LoginAsync();
        var accountant = await Fin.AccountantAsync(f, admin);
        var bank = await Fin.BankAsync(accountant, 10_000_000m);
        var cash = await CashFundAsync(accountant);

        // ---- interest in: own number, one transaction
        var interest = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>(Url, Voucher("IN", "INTEREST", bank.Id, 150_000m, "Lãi tiền gửi tháng")));
        Assert.StartsWith("PTK-", interest.VoucherNo);
        Assert.Equal(("POSTED", 1, "IN", bank.Id), (interest.Status, interest.Transactions.Count, interest.Transactions[0].Direction, interest.Transactions[0].BankAccountId));
        Assert.True(interest.CanManage);
        Assert.Equal(10_150_000m, await BalanceAsync(accountant, bank.Id));
        var txns = await accountant.OkAsync(accountant.GetAsync<PagedResult<BankTxnDto>>($"/api/bank-accounts/{bank.Id}/transactions"));
        Assert.Equal(interest.VoucherNo, txns.Items.Single(t => t.Id == interest.Transactions[0].Id).CashVoucherNo);

        // ---- validation
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>(Url, Voucher("IN", "BANK_FEE", bank.Id, 1_000m))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>(Url, Voucher("OUT", "TRANSFER", bank.Id, 1_000m))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>(Url, Voucher("OUT", "TRANSFER", bank.Id, 1_000m, targetId: bank.Id))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>(Url, Voucher("OUT", "BANK_FEE", bank.Id, 1_000m, targetId: cash.Id))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>(Url, Voucher("OUT", "BANK_FEE", bank.Id, 1_000.5m))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>(Url, Voucher("OUT", "BANK_FEE", bank.Id, 1_000m, " "))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>(Url,
            Voucher("OUT", "BANK_FEE", bank.Id, 1_000m, date: TodayDate.AddDays(1).ToString("yyyy-MM-dd")))).Status);
        Assert.Equal("INSUFFICIENT_BALANCE", (await accountant.PostAsync<CashVoucherDetail>(Url, Voucher("OUT", "TAX", bank.Id, 20_000_000m))).Error!.Code);

        // ---- bank fee with a reference; the same reference again is refused
        var feeRef = TestData.Unique("FT");
        var fee = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>(Url, Voucher("OUT", "BANK_FEE", bank.Id, 11_000m, "Phí chuyển tiền", reference: feeRef)));
        Assert.StartsWith("PCK-", fee.VoucherNo);
        Assert.Equal("DUPLICATE_BANK_REFERENCE", (await accountant.PostAsync<CashVoucherDetail>(Url, Voucher("OUT", "BANK_FEE", bank.Id, 11_000m, reference: feeRef))).Error!.Code);

        // ---- cash withdrawn from the bank into the cash fund: one voucher, OUT + IN
        var transfer = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>(Url, Voucher("OUT", "TRANSFER", bank.Id, 2_000_000m, "Rút tiền về quỹ", targetId: cash.Id)));
        Assert.Equal((2, cash.Id), (transfer.Transactions.Count, transfer.TargetAccountId));
        Assert.Equal((8_139_000m, 2_000_000m), (await BalanceAsync(accountant, bank.Id), await BalanceAsync(accountant, cash.Id)));

        // ---- the voucher's transaction is corrected through the voucher only
        Assert.Equal("TXN_LINKED", (await accountant.PostAsync<bool>($"/api/bank-accounts/{bank.Id}/transactions/{fee.Transactions[0].Id}/void",
            new { reason = "x" })).Error!.Code);

        // ---- salary paid in cash
        var salary = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>(Url, Voucher("OUT", "SALARY", cash.Id, 1_500_000m, "Lương bảo vệ", person: "Nguyễn Văn A")));
        Assert.Equal(("Nguyễn Văn A", "CASH"), (salary.PersonName, salary.AccountType));
        Assert.Equal(500_000m, await BalanceAsync(accountant, cash.Id));

        // ---- cancelling the transfer would leave the cash fund negative; cancel the salary first
        Assert.Equal("INSUFFICIENT_BALANCE", (await accountant.PostAsync<CashVoucherDetail>($"{Url}/{transfer.Id}/cancel", new { reason = "Nhầm" })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>($"{Url}/{salary.Id}/cancel", new { reason = " " })).Status);
        salary = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>($"{Url}/{salary.Id}/cancel", new { reason = "Chi trùng" }));
        Assert.Equal(("CANCELLED", "Chi trùng", "VOID"), (salary.Status, salary.CancelReason, salary.Transactions.Single().Status));
        transfer = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>($"{Url}/{transfer.Id}/cancel", new { reason = "Không rút" }));
        Assert.All(transfer.Transactions, t => Assert.Equal("VOID", t.Status));
        Assert.Equal((10_139_000m, 0m), (await BalanceAsync(accountant, bank.Id), await BalanceAsync(accountant, cash.Id)));
        Assert.Equal("INVALID_STATUS", (await accountant.PostAsync<CashVoucherDetail>($"{Url}/{transfer.Id}/cancel", new { reason = "x" })).Error!.Code);

        // ---- list / summary per account (a transfer shows on both accounts)
        var list = await accountant.OkAsync(accountant.GetAsync<PagedResult<CashVoucherListItem>>($"{Url}?bankAccountId={cash.Id}"));
        Assert.Equal(2, list.Total);
        var sum = await accountant.OkAsync(accountant.GetAsync<CashVoucherSummary>($"{Url}/summary?bankAccountId={bank.Id}"));
        Assert.Equal((1, 150_000m, 1, 11_000m, 0, 1), (sum.InCount, sum.InAmount, sum.OutCount, sum.OutAmount, sum.TransferCount, sum.Cancelled));
        var outs = await accountant.OkAsync(accountant.GetAsync<PagedResult<CashVoucherListItem>>($"{Url}?bankAccountId={bank.Id}&direction=OUT&status=POSTED"));
        Assert.Equal(fee.Id, outs.Items.Single().Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.GetAsync<PagedResult<CashVoucherListItem>>($"{Url}?category=NOPE")).Status);

        // ---- rights
        var engineer = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "eng", [("SITE_ENGINEER", "COMPANY", null)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync<PagedResult<CashVoucherListItem>>(Url)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync<CashVoucherDetail>($"{Url}/{fee.Id}")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsync<CashVoucherDetail>(Url, Voucher("IN", "INTEREST", bank.Id, 1_000m))).Status);
    }

    [Fact]
    public async Task Vouchers_are_recorded_from_statement_lines_on_either_side_of_a_transfer()
    {
        var admin = await f.LoginAsync();
        var accountant = await Fin.AccountantAsync(f, admin);
        var bank = await Fin.BankAsync(accountant, 5_000_000m);
        var other = await Fin.BankAsync(accountant, 0m);
        var vn = TodayDate.ToString("dd/MM/yyyy");
        var (r1, r2) = (TestData.Unique("FT"), TestData.Unique("FT"));
        var csv = $"Ngày,Số tham chiếu,Ghi nợ,Ghi có,Nội dung\n{vn},{r1},,\"80.000\",Lai tien gui\n{vn},{r2},\"1.000.000\",,Chuyen sang TK khac\n";
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/csv");
        form.Add(file, "file", "sk.csv");
        form.Add(new StringContent(bank.Id.ToString()), "bankAccountId");
        var st = await accountant.OkAsync(accountant.SendFormAsync<BankStatementDetail>("/api/bank-statements", form));
        var lines = (await accountant.OkAsync(accountant.GetAsync<PagedResult<StatementLineDto>>($"/api/bank-statements/{st.Id}/lines"))).Items;
        var lIn = lines.Single(l => l.Reference == r1);
        var lOut = lines.Single(l => l.Reference == r2);

        // wrong direction / amount / account for the line
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>(Url,
            Voucher("OUT", "BANK_FEE", bank.Id, 80_000m, statementLineId: lIn.Id))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>(Url,
            Voucher("IN", "INTEREST", bank.Id, 81_000m, statementLineId: lIn.Id))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>(Url,
            Voucher("IN", "INTEREST", other.Id, 80_000m, statementLineId: lIn.Id))).Status);

        var interest = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>(Url, Voucher("IN", "INTEREST", bank.Id, 80_000m, "Lãi", statementLineId: lIn.Id)));
        Assert.Equal(r1, interest.Reference);

        // the OUT line of the source account records the transfer; the reference lands on both accounts
        var transfer = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>(Url,
            Voucher("OUT", "TRANSFER", bank.Id, 1_000_000m, "Chuyển vốn", targetId: other.Id, statementLineId: lOut.Id)));
        Assert.Equal(r2, transfer.Reference);
        Assert.Equal((4_080_000m, 1_000_000m), (await BalanceAsync(accountant, bank.Id), await BalanceAsync(accountant, other.Id)));
        lines = (await accountant.OkAsync(accountant.GetAsync<PagedResult<StatementLineDto>>($"/api/bank-statements/{st.Id}/lines"))).Items;
        Assert.Equal((interest.VoucherNo, transfer.VoucherNo), (lines.Single(l => l.Id == lIn.Id).CashVoucherNo, lines.Single(l => l.Id == lOut.Id).CashVoucherNo));
        Assert.Equal("STATEMENT_LINE_RESOLVED", (await accountant.PostAsync<CashVoucherDetail>(Url,
            Voucher("IN", "INTEREST", bank.Id, 80_000m, statementLineId: lIn.Id))).Error!.Code);

        // cancelling the transfer voids both sides and frees its statement line
        await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>($"{Url}/{transfer.Id}/cancel", new { reason = "Sai tài khoản nhận" }));
        lines = (await accountant.OkAsync(accountant.GetAsync<PagedResult<StatementLineDto>>($"/api/bank-statements/{st.Id}/lines"))).Items;
        Assert.Equal("UNMATCHED", lines.Single(l => l.Id == lOut.Id).Status);
        Assert.Equal((5_080_000m, 0m), (await BalanceAsync(accountant, bank.Id), await BalanceAsync(accountant, other.Id)));
    }
}
