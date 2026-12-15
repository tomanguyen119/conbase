using System.Net;
using System.Text;
using Conbase.Application.Finance;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Bank statement import: the file is read into lines without moving money; lines are matched to transactions already recorded (by reference, by
/// date + amount, by hand), or recorded from the line as a receipt voucher / bank fee, or ignored. Importing the same file twice adds nothing, and a
/// transaction voided later (cancelled voucher) frees its line again.
/// </summary>
[Collection("api")]
public class BankStatementTests(ConbaseFactory f)
{
    private const string Url = "/api/bank-statements";
    private static readonly DateOnly TodayDate = DateOnly.FromDateTime(DateTime.Today);
    private static readonly string Today = TodayDate.ToString("yyyy-MM-dd");
    private static readonly string Vn = TodayDate.ToString("dd/MM/yyyy");

    private static MultipartFormDataContent Form(long bankId, string csv, string name = "saoke.csv")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray());
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/csv");
        form.Add(file, "file", name);
        form.Add(new StringContent(bankId.ToString()), "bankAccountId");
        return form;
    }

    private static async Task<IReadOnlyList<StatementLineDto>> LinesAsync(ApiClient api, long id, string? status = null) =>
        (await api.OkAsync(api.GetAsync<PagedResult<StatementLineDto>>($"{Url}/{id}/lines?pageSize=100{(status is null ? "" : "&status=" + status)}"))).Items;

    [Fact]
    public async Task Statement_lines_are_matched_recorded_or_ignored_without_moving_money_twice()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var customer = await TestData.CreateInvestorAsync(admin);
        var bank = await Fin.BankAsync(accountant, 0m);

        var inv = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>("/api/ar-invoices", new
        {
            projectId = project.Id, partnerId = customer.Id, contractId = (long?)null, paymentClaimId = (long?)null, invoiceSeries = "1C26TSK",
            invoiceNo = TestData.Unique("SK"), invoiceDate = Today, subtotalAmount = 3_000_000m, vatAmount = 0m, description = "Bán vật tư thừa",
        }));
        inv = await accountant.OkAsync(accountant.PostAsync<ArInvoiceDetail>($"/api/ar-invoices/{inv.Id}/post", null));
        var receivable = await accountant.OkAsync(accountant.GetAsync<ReceivableDetail>($"/api/receivables/{inv.ReceivableId}"));

        // already in Conbase before the statement arrives: a receipt with the bank reference, and interest recorded by hand without one
        var ref1 = TestData.Unique("FT");
        var early = await accountant.OkAsync(accountant.PostAsync<ReceiptVoucherDetail>("/api/receipt-vouchers", new
            { partnerId = (long?)null, bankAccountId = bank.Id, receiptDate = Today, bankReference = ref1, amount = 1_000_000m }));
        var interest = await accountant.OkAsync(accountant.PostAsync<BankTxnDto>($"/api/bank-accounts/{bank.Id}/transactions", new
            { txnDate = Today, direction = "IN", amount = 500_000m, description = "Lãi tiền gửi tháng", counterpartyName = (string?)null, reference = (string?)null }));

        var (ref3, ref4, ref5) = (TestData.Unique("FT"), TestData.Unique("FT"), TestData.Unique("FT"));
        var csv = $"""
            SAO KÊ TÀI KHOẢN
            Số tài khoản: {bank.AccountNo}
            Ngày giao dịch,Số tham chiếu,Số tiền ghi nợ,Số tiền ghi có,Số dư,Mô tả
            {Vn},{ref1},,"1.000.000","1.000.000",Thu tien khach hang
            {Vn},,,"500.000","1.500.000",LAI TIEN GUI
            {Vn},{ref3},,"3.000.000","4.500.000",CK thanh toan {receivable.ReceivableNo.Replace("-", "")}
            {Vn},{ref4},"22.000",,"4.478.000",Phi chuyen tien
            {Vn},{ref5},"7.000",,"4.471.000",Phi SMS banking
            Tổng cộng,,"29.000","4.500.000",,
            """;

        // ---- preview: columns detected, totals, nothing saved
        var preview = await accountant.OkAsync(accountant.SendFormAsync<StatementPreview>($"{Url}/preview", Form(bank.Id, csv)));
        Assert.Equal((5, 3, 4_500_000m, 2, 29_000m, 0, 0), (preview.LineCount, preview.InCount, preview.InAmount, preview.OutCount, preview.OutAmount,
            preview.DuplicateCount, preview.ErrorCount));
        Assert.Equal((3, 0, 3, 2, 1, 5), (preview.Map!.HeaderRow, preview.Map.DateColumn, preview.Map.CreditColumn, preview.Map.DebitColumn,
            preview.Map.ReferenceColumn, preview.Map.DescriptionColumn));
        Assert.Equal((4, true, "ASC", 0m, 4_471_000m, TodayDate), (preview.Map.BalanceColumn, preview.Balances!.Consistent, preview.Balances.Order,
            preview.Balances.Opening, preview.Balances.Closing, preview.Balances.ClosingDate));
        Assert.Equal(1_500_000m, (await accountant.OkAsync(accountant.GetAsync<BankAccountDto>($"/api/bank-accounts/{bank.Id}"))).Balance);

        // ---- validation
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.SendFormAsync<BankStatementDetail>(Url, Form(bank.Id, "a,b\n1,2"))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.SendFormAsync<BankStatementDetail>(Url, Form(bank.Id, csv, "saoke.xls"))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.SendFormAsync<BankStatementDetail>(Url,
            Form(bank.Id, $"Ngày,Ghi có,Nội dung\n{Vn},abc,loi\n"))).Status);                                     // unreadable money is never guessed
        Assert.Equal(HttpStatusCode.NotFound, (await accountant.SendFormAsync<BankStatementDetail>(Url, Form(999_999_999, csv))).Status);

        // ---- import: the receipt matches by reference, the interest by date + amount
        var st = await accountant.OkAsync(accountant.SendFormAsync<BankStatementDetail>(Url, Form(bank.Id, csv)));
        Assert.Equal((5, 2, 0, 3, 4_500_000m, 29_000m, 3_000_000m), (st.LineCount, st.Matched, st.Ignored, st.Unmatched, st.InAmount, st.OutAmount, st.UnmatchedIn));
        // the bank's closing balance (from the file's balance column) against the book: the three unmatched lines are the difference
        Assert.Equal((0m, 4_471_000m, TodayDate, 1_500_000m, 2_971_000m), (st.OpeningBalance, st.ClosingBalance, st.BalanceDate, st.BookBalance,
            st.BalanceDifference));
        var lines = await LinesAsync(accountant, st.Id);
        var l1 = lines.Single(l => l.Reference == ref1);
        Assert.Equal(("MATCHED", "REF", early.VoucherNo), (l1.Status, l1.MatchMethod, l1.ReceiptVoucherNo));
        var l2 = lines.Single(l => l.Amount == 500_000m);
        Assert.Equal(("MATCHED", "DATE_AMT", interest.Id), (l2.Status, l2.MatchMethod, l2.BankTransactionId));
        Assert.Equal(1_500_000m, (await accountant.OkAsync(accountant.GetAsync<BankAccountDto>($"/api/bank-accounts/{bank.Id}"))).Balance);

        // ---- the same file again: nothing new
        Assert.Equal("STATEMENT_NO_NEW_LINES", (await accountant.SendFormAsync<BankStatementDetail>(Url, Form(bank.Id, csv))).Error!.Code);
        var again = await accountant.OkAsync(accountant.SendFormAsync<StatementPreview>($"{Url}/preview", Form(bank.Id, csv)));
        Assert.Equal((0, 5), (again.LineCount, again.DuplicateCount));

        // ---- the customer's payment: suggestions from the description, then a receipt voucher recorded from the line
        var l3 = lines.Single(l => l.Reference == ref3);
        var cand = await accountant.OkAsync(accountant.GetAsync<StatementLineCandidates>($"{Url}/lines/{l3.Id}/candidates"));
        Assert.Empty(cand.Transactions);
        Assert.Equal(customer.Id, cand.SuggestedPartnerId);
        Assert.Equal(receivable.Id, cand.Receivables.Single().Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<ReceiptVoucherDetail>("/api/receipt-vouchers", new   // amount must be the line's
        {
            partnerId = customer.Id, bankAccountId = bank.Id, receiptDate = Today, bankReference = (string?)null, statementLineId = l3.Id,
            allocations = new[] { new { receivableId = receivable.Id, amount = 2_000_000m } },
        })).Status);
        var rv = await accountant.OkAsync(accountant.PostAsync<ReceiptVoucherDetail>("/api/receipt-vouchers", new
        {
            partnerId = customer.Id, bankAccountId = bank.Id, receiptDate = Today, bankReference = (string?)null, statementLineId = l3.Id,
            allocations = new[] { new { receivableId = receivable.Id, amount = 3_000_000m } },
        }));
        Assert.Equal(ref3, rv.BankReference);
        var l3After = (await LinesAsync(accountant, st.Id)).Single(l => l.Id == l3.Id);
        Assert.Equal(("MATCHED", "CREATED", rv.VoucherNo), (l3After.Status, l3After.MatchMethod, l3After.ReceiptVoucherNo));
        Assert.Equal("STATEMENT_LINE_RESOLVED", (await accountant.PostAsync<ReceiptVoucherDetail>("/api/receipt-vouchers", new
        {
            partnerId = (long?)null, bankAccountId = bank.Id, receiptDate = Today, bankReference = TestData.Unique("FT"), statementLineId = l3.Id, amount = 3_000_000m,
        })).Error!.Code);

        // ---- bank fee recorded from its line; SMS fee ignored (and restored once)
        var l4 = lines.Single(l => l.Reference == ref4);
        var fee = await accountant.OkAsync(accountant.PostAsync<BankTxnDto>($"/api/bank-accounts/{bank.Id}/transactions", new
            { txnDate = Today, direction = "OUT", amount = 22_000m, description = "Phí chuyển tiền", counterpartyName = (string?)null, reference = (string?)null, statementLineId = l4.Id }));
        Assert.Equal((ref4, "STATEMENT_IMPORT"), (fee.Reference, fee.Source));
        var l5 = lines.Single(l => l.Reference == ref5);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<StatementLineDto>($"{Url}/lines/{l5.Id}/ignore", new { reason = " " })).Status);
        Assert.Equal("IGNORED", (await accountant.OkAsync(accountant.PostAsync<StatementLineDto>($"{Url}/lines/{l5.Id}/ignore", new { reason = "Phí SMS hạch toán cuối tháng" }))).Status);
        Assert.Equal("UNMATCHED", (await accountant.OkAsync(accountant.PostAsync<StatementLineDto>($"{Url}/lines/{l5.Id}/restore", null))).Status);
        Assert.Equal("IGNORED", (await accountant.OkAsync(accountant.PostAsync<StatementLineDto>($"{Url}/lines/{l5.Id}/ignore", new { reason = "Phí SMS hạch toán cuối tháng" }))).Status);

        // ---- manual matching: unmatch the interest line, match it back by hand; a transaction of another amount is refused
        Assert.Equal("UNMATCHED", (await accountant.OkAsync(accountant.PostAsync<StatementLineDto>($"{Url}/lines/{l2.Id}/unmatch", null))).Status);
        var c2 = await accountant.OkAsync(accountant.GetAsync<StatementLineCandidates>($"{Url}/lines/{l2.Id}/candidates"));
        Assert.Equal(interest.Id, c2.Transactions.Single().Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<StatementLineDto>($"{Url}/lines/{l2.Id}/match", new { bankTransactionId = fee.Id })).Status);
        var m2 = await accountant.OkAsync(accountant.PostAsync<StatementLineDto>($"{Url}/lines/{l2.Id}/match", new { bankTransactionId = interest.Id }));
        Assert.Equal(("MATCHED", "MANUAL"), (m2.Status, m2.MatchMethod));
        Assert.Equal("STATEMENT_LINE_RESOLVED", (await accountant.PostAsync<StatementLineDto>($"{Url}/lines/{l1.Id}/match",
            new { bankTransactionId = interest.Id })).Error!.Code);                                                   // the line is matched already

        st = await accountant.OkAsync(accountant.GetAsync<BankStatementDetail>($"{Url}/{st.Id}"));
        Assert.Equal((4, 1, 0), (st.Matched, st.Ignored, st.Unmatched));
        Assert.Equal((4_478_000m, -7_000m), (st.BookBalance, st.BalanceDifference));                              // only the ignored SMS fee is left
        Assert.Equal(4_478_000m, (await accountant.OkAsync(accountant.GetAsync<BankAccountDto>($"/api/bank-accounts/{bank.Id}"))).Balance);
        Assert.Equal("STATEMENT_HAS_MATCHES", (await accountant.DeleteAsync<bool>($"{Url}/{st.Id}")).Error!.Code);

        // ---- the voucher is cancelled later: its line needs a document again; re-running the match finds nothing new for it
        await accountant.OkAsync(accountant.PostAsync<ReceiptVoucherDetail>($"/api/receipt-vouchers/{rv.Id}/cancel", new { reason = "Ghi nhầm khách hàng" }));
        Assert.Equal("UNMATCHED", (await LinesAsync(accountant, st.Id)).Single(l => l.Id == l3.Id).Status);
        st = await accountant.OkAsync(accountant.PostAsync<BankStatementDetail>($"{Url}/{st.Id}/auto-match", null));
        Assert.Equal((3, 1), (st.Matched, st.Unmatched));

        var list = await accountant.OkAsync(accountant.GetAsync<PagedResult<BankStatementListItem>>($"{Url}?bankAccountId={bank.Id}"));
        Assert.Equal((st.Id, "saoke.csv", 3, 1, 1), (list.Items.Single().Id, list.Items.Single().FileName, list.Items.Single().Matched,
            list.Items.Single().Ignored, list.Items.Single().Unmatched));

        // ---- cash / bank book of the period: posted movements only (the cancelled voucher's transaction is void), running balance
        var book = await accountant.OkAsync(accountant.GetAsync<BankBook>($"/api/bank-accounts/{bank.Id}/book?from={Today}&to={Today}"));
        Assert.Equal((0m, 1_500_000m, 22_000m, 1_478_000m, 3), (book.OpeningBalance, book.TotalIn, book.TotalOut, book.ClosingBalance, book.Lines.Count));
        Assert.Equal(1_478_000m, book.Lines[^1].Balance);
        Assert.Equal(("RECEIPT", early.VoucherNo), (book.Lines[0].DocKind, book.Lines[0].DocNo));
        Assert.Equal(1_478_000m, (await accountant.OkAsync(accountant.GetAsync<BankBook>(
            $"/api/bank-accounts/{bank.Id}/book?from={TodayDate.AddDays(1):yyyy-MM-dd}&to={TodayDate.AddDays(1):yyyy-MM-dd}"))).OpeningBalance);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.GetAsync<BankBook>($"/api/bank-accounts/{bank.Id}/book?from={Today}&to={TodayDate.AddDays(-1):yyyy-MM-dd}")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.GetAsync<BankBook>($"/api/bank-accounts/{bank.Id}/book?to={Today}")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.GetAsync<BankBook>($"/api/bank-accounts/{bank.Id}/book?from=2024-01-01&to={Today}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await accountant.GetAsync<BankBook>($"/api/bank-accounts/999999999/book?from={Today}&to={Today}")).Status);

        // ---- rights: someone without bank rights sees nothing
        var engineer = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "eng", [("SITE_ENGINEER", "COMPANY", null)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync<BankStatementDetail>($"{Url}/{st.Id}")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.SendFormAsync<StatementPreview>($"{Url}/preview", Form(bank.Id, csv))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync<BankBook>($"/api/bank-accounts/{bank.Id}/book?from={Today}&to={Today}")).Status);
    }

    [Fact]
    public async Task An_empty_statement_can_be_deleted_and_reimported()
    {
        var admin = await f.LoginAsync();
        var accountant = await Fin.AccountantAsync(f, admin);
        var bank = await Fin.BankAsync(accountant, 1_000_000m);
        var csv = $"Transaction date;Reference;Amount;Description\n{Vn};{TestData.Unique("X")};-120000;Bank fee\n{Vn};{TestData.Unique("X")};+2.500.000;Customer payment\n";
        var st = await accountant.OkAsync(accountant.SendFormAsync<BankStatementDetail>(Url, Form(bank.Id, csv)));
        Assert.Equal((2, 0, 2, 2_500_000m, 120_000m), (st.LineCount, st.Matched, st.Unmatched, st.InAmount, st.OutAmount));
        await accountant.OkAsync(accountant.DeleteAsync<bool>($"{Url}/{st.Id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await accountant.GetAsync<BankStatementDetail>($"{Url}/{st.Id}")).Status);
        st = await accountant.OkAsync(accountant.SendFormAsync<BankStatementDetail>(Url, Form(bank.Id, csv)));
        Assert.Equal(2, st.LineCount);
    }
}
