using System.Net;
using System.Text;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Jobs;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Statements from MT940 / .xls files and from a bank connection (contract v1, served by <see cref="FakeBankApi"/>): same duplicate detection,
/// balance check and matching as file imports; the account and currency must be the account's; the secret is write-only and never echoed.
/// </summary>
[Collection("api")]
public class BankConnectionTests(ConbaseFactory f)
{
    private static readonly DateOnly TodayDate = DateOnly.FromDateTime(DateTime.Today);
    private static string Yymmdd(DateOnly d) => d.ToString("yyMMdd");

    private static MultipartFormDataContent Form(long bankId, byte[] bytes, string name)
    {
        var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes), "file", name);
        form.Add(new StringContent(bankId.ToString()), "bankAccountId");
        return form;
    }

    private static string Mt940(string account, string currency, DateOnly day, string reference) => $"""
        :20:STMT{Yymmdd(day)}
        :25:VCBVVNVX/{account}
        :28C:1/1
        :60F:C{Yymmdd(day)}{currency}0,
        :61:{Yymmdd(day)}{day:MMdd}C2000000,NTRF{reference}//{reference}
        :86:/ORDP//NAME/CONG TY ABC/REMI/THANH TOAN DOT 1
        :61:{Yymmdd(day)}{day:MMdd}D11000,NCHGNONREF
        :86:PHI DICH VU
        :62F:C{Yymmdd(day)}{currency}1989000,
        """;

    [Fact]
    public async Task Mt940_and_xls_files_import_like_excel_and_must_belong_to_the_account()
    {
        var admin = await f.LoginAsync();
        var accountant = await Fin.AccountantAsync(f, admin);
        var bank = await Fin.BankAsync(accountant, 0m);
        var reference = TestData.Unique("FT");
        var mt = Encoding.ASCII.GetBytes(Mt940(bank.AccountNo, "VND", TodayDate, reference));

        var preview = await accountant.OkAsync(accountant.SendFormAsync<StatementPreview>("/api/bank-statements/preview", Form(bank.Id, mt, "vcb.sta")));
        Assert.Equal(("MT940", 2, 1, 2_000_000m, 1, 11_000m, 0), (preview.Format, preview.LineCount, preview.InCount, preview.InAmount, preview.OutCount,
            preview.OutAmount, preview.ErrorCount));
        Assert.Equal((true, 0m, 1_989_000m), (preview.Balances!.Consistent, preview.Balances.Opening, preview.Balances.Closing));
        Assert.Equal("CONG TY ABC", preview.Sample[0].CounterpartyName);

        var st = await accountant.OkAsync(accountant.SendFormAsync<BankStatementDetail>("/api/bank-statements", Form(bank.Id, mt, "vcb.sta")));
        Assert.Equal(("MT940", 2, 1_989_000m), (st.Format, st.LineCount, st.ClosingBalance));
        Assert.Equal("STATEMENT_NO_NEW_LINES", (await accountant.SendFormAsync<BankStatementDetail>("/api/bank-statements", Form(bank.Id, mt, "vcb.sta"))).Error!.Code);

        // another account's or another currency's MT940 is refused before anything is read into the account
        var otherAccount = Encoding.ASCII.GetBytes(Mt940("9999888877", "VND", TodayDate, TestData.Unique("FT")));
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.SendFormAsync<StatementPreview>("/api/bank-statements/preview", Form(bank.Id, otherAccount, "x.sta"))).Status);
        var usd = Encoding.ASCII.GetBytes(Mt940(bank.AccountNo, "USD", TodayDate, TestData.Unique("FT")));
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.SendFormAsync<StatementPreview>("/api/bank-statements/preview", Form(bank.Id, usd, "x.mt940"))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.SendFormAsync<StatementPreview>("/api/bank-statements/preview",
            Form(bank.Id, Encoding.ASCII.GetBytes("hello"), "notes.txt"))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.SendFormAsync<StatementPreview>("/api/bank-statements/preview",
            Form(bank.Id, Encoding.ASCII.GetBytes("x"), "saoke.pdf"))).Status);

        // a binary Excel 97-2003 statement (2026-03-02 / 03): previewed with its own format label
        var xls = await accountant.OkAsync(accountant.SendFormAsync<StatementPreview>("/api/bank-statements/preview",
            Form(bank.Id, Convert.FromBase64String(Unit.StatementFormatTests.BiffXls), "saoke.xls")));
        Assert.Equal(("XLS", 2, 1_500_000m, 25_000m, true), (xls.Format, xls.LineCount, xls.InAmount, xls.OutAmount, xls.Balances!.Consistent));
        var list = await accountant.OkAsync(accountant.GetAsync<PagedResult<BankStatementListItem>>($"/api/bank-statements?bankAccountId={bank.Id}"));
        Assert.Equal("MT940", list.Items.Single().Format);
    }


    [Fact]
    public async Task A_bank_connection_fetches_new_transactions_into_statements_and_never_shows_its_secret()
    {
        var admin = await f.LoginAsync();
        var accountant = await Fin.AccountantAsync(f, admin);
        var bank = await Fin.BankAsync(accountant, 0m);
        var api = f.Bank;
        var (r1, r2, r3) = (TestData.Unique("FT"), TestData.Unique("FT"), TestData.Unique("FT"));
        var d = TodayDate.ToString("yyyy-MM-dd");
        api.Items[bank.AccountNo] =
        [
            new { date = d, direction = "C", amount = 5_000_000m, reference = r1, description = "CK thanh toan", counterpartyName = "CONG TY XYZ", balance = 5_000_000m },
            new { date = d, direction = "DEBIT", amount = 33_000m, reference = r2, description = "Phi quan ly tai khoan", balance = 4_967_000m },
            new { date = d, direction = "IN", amount = 120_000m, reference = r3, description = "Lai tien gui", balance = 5_087_000m },
        ];

        var providers = await accountant.OkAsync(accountant.GetAsync<List<BankProviderDto>>("/api/bank-connections/providers"));
        Assert.Contains(providers, p => p.Code == "CONBASE_JSON" && p.NeedsSecret);

        // configuring needs integration rights; an internal address or a missing secret is refused
        var input = new
        {
            bankAccountId = bank.Id, providerCode = "CONBASE_JSON", baseUrl = (string?)"https://bank-gateway.example.vn/v1", clientId = "conbase-test",
            secret = (string?)"s3cret-token-value", syncIntervalMinutes = (int?)null, lookbackDays = 2, isActive = true, rowVersion = default(string),
        };
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.PostAsync<BankConnectionDto>("/api/bank-connections", input)).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<BankConnectionDto>("/api/bank-connections", input with { baseUrl = "https://127.0.0.1/api" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<BankConnectionDto>("/api/bank-connections", input with { secret = (string?)null })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<BankConnectionDto>("/api/bank-connections", input with { syncIntervalMinutes = (int?)30 })).Status);
        var conn = await admin.OkAsync(admin.PostAsync<BankConnectionDto>("/api/bank-connections", input));
        Assert.Equal((true, "••••••••", "API chuẩn Conbase (JSON)"), (conn.HasSecret, conn.SecretHint, conn.ProviderName));

        // first fetch: the three lines become a statement of format API, with consistent balances; the request carried the secret and client id
        var run = await accountant.OkAsync(accountant.PostAsync<BankConnectionRunDto>($"/api/bank-connections/{conn.Id}/sync", null));
        Assert.Equal(("OK", 3, 0, "MANUAL"), (run.Status, run.LineCount, run.Duplicates, run.TriggerKind));
        var call = api.Calls.Last(c => c.Url.Contains(Uri.EscapeDataString(bank.AccountNo)));
        Assert.Equal(("Bearer s3cret-token-value", "conbase-test"), (call.Authorization, call.ClientId));
        // the server's "today" is Vietnam time: near midnight UTC it is already the next day
        Assert.True(call.Url.Contains($"to={d}") || call.Url.Contains($"to={TodayDate.AddDays(1):yyyy-MM-dd}"), call.Url);
        var st = await accountant.OkAsync(accountant.GetAsync<BankStatementDetail>($"/api/bank-statements/{run.StatementId}"));
        Assert.Equal(("API", 3, 5_087_000m, 5_120_000m, 33_000m), (st.Format, st.LineCount, st.ClosingBalance, st.InAmount, st.OutAmount));

        // second fetch: nothing new; a new transaction later is the only line of the next statement
        Assert.Equal("NO_NEW", (await accountant.OkAsync(accountant.PostAsync<BankConnectionRunDto>($"/api/bank-connections/{conn.Id}/sync", null))).Status);
        api.Items[bank.AccountNo].Add(new { date = d, direction = "OUT", amount = 11_000m, reference = TestData.Unique("FT"), description = "Phi SMS", balance = 5_076_000m });
        var run3 = await accountant.OkAsync(accountant.PostAsync<BankConnectionRunDto>($"/api/bank-connections/{conn.Id}/sync", null));
        Assert.Equal(("OK", 1, 3), (run3.Status, run3.LineCount, run3.Duplicates));

        // the bank's errors and foreign data become a FAILED run with a message (no secret, no body), never a half import
        api.FailWith = HttpStatusCode.Unauthorized;
        var failed = await accountant.OkAsync(accountant.PostAsync<BankConnectionRunDto>($"/api/bank-connections/{conn.Id}/sync", null));
        Assert.Equal("FAILED", failed.Status);
        Assert.DoesNotContain("s3cret", failed.Message);
        Assert.DoesNotContain("internal detail", failed.Message);
        api.FailWith = null;
        api.AccountOverride = "1234567890123";
        Assert.Equal("FAILED", (await accountant.OkAsync(accountant.PostAsync<BankConnectionRunDto>($"/api/bank-connections/{conn.Id}/sync", null))).Status);
        api.AccountOverride = null;
        api.Items[bank.AccountNo].Add(new { date = d, direction = "IN", amount = 10.5m, reference = TestData.Unique("FT") });
        var bad = await accountant.OkAsync(accountant.PostAsync<BankConnectionRunDto>($"/api/bank-connections/{conn.Id}/sync", null));
        Assert.Equal(("FAILED", 0), (bad.Status, bad.LineCount));
        api.Items[bank.AccountNo].RemoveAt(api.Items[bank.AccountNo].Count - 1);

        // the secret is never returned and is not in the audit log; changing the server needs the secret again
        await using var db = f.OpenDb();
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE AfterJson LIKE N'%s3cret%' OR BeforeJson LIKE N'%s3cret%'"));
        Assert.DoesNotContain("s3cret", await db.ExecuteScalarAsync<string>("SELECT SecretEncrypted FROM pay.BankConnection WHERE Id = @id", new { id = conn.Id }));
        var fresh = await admin.OkAsync(admin.GetAsync<BankConnectionDto>($"/api/bank-connections/{conn.Id}"));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<BankConnectionDto>("/api/bank-connections", input with
        {
            baseUrl = "https://other-gateway.example.vn", secret = (string?)null, rowVersion = fresh.RowVersion,
        })).Status);
        var runs = await accountant.OkAsync(accountant.GetAsync<List<BankConnectionRunDto>>($"/api/bank-connections/{conn.Id}/runs"));
        Assert.Equal(6, runs.Count);

        // paused: no fetch; scheduled: the scheduler fetches due connections under the system identity
        var paused = await admin.OkAsync(admin.PostAsync<BankConnectionDto>("/api/bank-connections", input with { secret = (string?)null, isActive = false, rowVersion = fresh.RowVersion }));
        Assert.Equal("CONNECTION_INACTIVE", (await accountant.PostAsync<BankConnectionRunDto>($"/api/bank-connections/{conn.Id}/sync", null)).Error!.Code);
        await admin.OkAsync(admin.PostAsync<BankConnectionDto>("/api/bank-connections", input with { secret = (string?)null, syncIntervalMinutes = (int?)60, rowVersion = paused.RowVersion }));
        await db.ExecuteAsync("UPDATE pay.BankConnection SET LastSyncAt = DATEADD(hour, -2, SYSUTCDATETIME()) WHERE Id = @id", new { id = conn.Id });
        using (var scope = f.Services.CreateScope())
            await Assert.ThrowsAsync<ForbiddenException>(() => scope.ServiceProvider.GetRequiredService<BankConnectionService>().RunScheduledAsync(conn.Id));
        var scheduler = new BankConnectionScheduler(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), NullLogger<BankConnectionScheduler>.Instance);
        Assert.True(await scheduler.RunOnceAsync(CancellationToken.None) >= 1);
        var last = (await accountant.OkAsync(accountant.GetAsync<List<BankConnectionRunDto>>($"/api/bank-connections/{conn.Id}/runs")))[0];
        Assert.Equal(("SCHEDULE", "NO_NEW", (string?)null), (last.TriggerKind, last.Status, last.CreatedByName));
    }
}
