using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Conbase.Application.Finance;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// SePay: webhooks authenticated by the connection's key (which alone decides tenant, company and account), stored once per SePay id in the day's
/// webhook statement and matched like an imported line; the API catch-up skips what the webhook already brought. The key is shown once and never stored.
/// </summary>
[Collection("api")]
public class SePayTests(ConbaseFactory f)
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private static object Hook(long id, string account, string type, decimal amount, string? reference, string content = "CK thanh toan") => new
    {
        id, gateway = "Vietcombank", transactionDate = $"{Today:yyyy-MM-dd} 10:15:00", accountNumber = account, subAccount = (string?)null, code = (string?)null,
        content, transferType = type, description = $"NGUYEN VAN A {content}", transferAmount = amount, accumulated = 0, referenceCode = reference,
    };

    private async Task<(HttpStatusCode Status, bool Success)> SendAsync(object body, string? key, bool form = false)
    {
        using var http = f.CreateClient();
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/integrations/sepay/webhook");
        if (key is not null) req.Headers.TryAddWithoutValidation("Authorization", $"Apikey {key}");
        if (form)
        {
            var fields = JsonSerializer.SerializeToElement(body).EnumerateObject()
                .Select(p => new KeyValuePair<string, string>(p.Name, p.Value.ValueKind == JsonValueKind.Null ? "" : p.Value.ToString()));
            req.Content = new FormUrlEncodedContent(fields);
        }
        else req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        var res = await http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (key is not null) Assert.DoesNotContain(key, text);
        using var doc = JsonDocument.Parse(text);
        return (res.StatusCode, doc.RootElement.GetProperty("success").GetBoolean());
    }

    private static async Task<BankConnectionDto> SePayConnectionAsync(ApiClient admin, long bankId, string token = "sepay-api-token-test") =>
        await admin.OkAsync(admin.PostAsync<BankConnectionDto>("/api/bank-connections", new
        {
            bankAccountId = bankId, providerCode = "SEPAY", baseUrl = (string?)null, clientId = (string?)null, secret = (string?)token,
            syncIntervalMinutes = (int?)null, lookbackDays = 3, isActive = true, rowVersion = default(string),
        }));

    [Fact]
    public async Task Webhooks_need_the_key_are_stored_once_matched_and_kept_to_the_connection_account()
    {
        var admin = await f.LoginAsync();
        var accountant = await Fin.AccountantAsync(f, admin);
        var bank = await Fin.BankAsync(accountant, 0m);
        var other = await Fin.BankAsync(accountant, 0m);
        var conn = await SePayConnectionAsync(admin, bank.Id);
        Assert.Equal(("SePay", false), (conn.ProviderName, conn.HasWebhookKey));

        // generating the key needs the configuration rights; it is returned once, only its hash is stored
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.PostAsync<WebhookKeyIssued>($"/api/bank-connections/{conn.Id}/webhook-key", null)).Status);
        var issued = await admin.OkAsync(admin.PostAsync<WebhookKeyIssued>($"/api/bank-connections/{conn.Id}/webhook-key", null));
        Assert.StartsWith(SePay.KeyPrefix, issued.Key);
        Assert.Equal(("/api/integrations/sepay/webhook", issued.Key[^4..]), (issued.Path, issued.Hint));
        var shown = await accountant.OkAsync(accountant.GetAsync<BankConnectionDto>($"/api/bank-connections/{conn.Id}"));
        Assert.Equal((true, issued.Hint), (shown.HasWebhookKey, shown.WebhookKeyHint));
        await using var db = f.OpenDb();
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE AfterJson LIKE @k OR BeforeJson LIKE @k", new { k = $"%{issued.Key}%" }));
        Assert.Equal(SePay.Hash(issued.Key), await db.ExecuteScalarAsync<byte[]>("SELECT WebhookKeyHash FROM pay.BankConnection WHERE Id = @id", new { id = conn.Id }));

        // a payment already recorded in Conbase with the bank reference: the webhook line matches it at once
        var reference = TestData.Unique("FT");
        await accountant.OkAsync(accountant.PostAsync<BankTxnDto>($"/api/bank-accounts/{bank.Id}/transactions", new
            { txnDate = Today, direction = "IN", amount = 2_500_000m, description = "Thu tien", counterpartyName = (string?)null, reference = (string?)reference }));
        var id1 = Random.Shared.NextInt64(1_000_000, 9_000_000_000);

        // no key, a wrong key or a malformed header: 401, nothing stored
        Assert.Equal((HttpStatusCode.Unauthorized, false), await SendAsync(Hook(id1, bank.AccountNo, "in", 2_500_000m, reference), null));
        Assert.Equal((HttpStatusCode.Unauthorized, false), await SendAsync(Hook(id1, bank.AccountNo, "in", 2_500_000m, reference), SePay.KeyPrefix + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM pay.BankStatementLine WHERE BankAccountId = @id", new { id = bank.Id }));

        // accepted: a WEBHOOK statement of the day with the line, matched by reference; the retry is a success but no second line
        Assert.Equal((HttpStatusCode.OK, true), await SendAsync(Hook(id1, bank.AccountNo, "in", 2_500_000m, reference), issued.Key));
        Assert.Equal((HttpStatusCode.OK, true), await SendAsync(Hook(id1, bank.AccountNo, "in", 2_500_000m, reference), issued.Key));
        // a second transaction (form body, no reference, money out) joins the same statement, waiting to be matched
        var id2 = id1 + 1;
        Assert.Equal((HttpStatusCode.OK, true), await SendAsync(Hook(id2, bank.AccountNo, "out", 22_000m, null, "Phi SMS"), issued.Key, form: true));
        var lines = (await db.QueryAsync<(long StatementId, string Status, string? MatchMethod, string ExternalId, string Direction, decimal Amount)>(
            "SELECT StatementId, Status, MatchMethod, ExternalId, Direction, Amount FROM pay.BankStatementLine WHERE BankAccountId = @id ORDER BY RowNo",
            new { id = bank.Id })).ToList();
        Assert.Equal(2, lines.Count);
        Assert.Equal(("MATCHED", "REF", id1.ToString()), (lines[0].Status, lines[0].MatchMethod, lines[0].ExternalId));
        Assert.Equal(("UNMATCHED", "OUT", 22_000m), (lines[1].Status, lines[1].Direction, lines[1].Amount));
        Assert.Equal(lines[0].StatementId, lines[1].StatementId);
        var st = await accountant.OkAsync(accountant.GetAsync<BankStatementDetail>($"/api/bank-statements/{lines[0].StatementId}"));
        Assert.Equal(("WEBHOOK", 2), (st.Format, st.LineCount));
        Assert.StartsWith("SePay webhook", st.FileName);

        // another account's transaction, a bad amount or a bad type: rejected and written to the history, nothing stored
        Assert.Equal((HttpStatusCode.UnprocessableEntity, false), await SendAsync(Hook(id1 + 2, other.AccountNo, "in", 1_000m, null), issued.Key));
        Assert.Equal((HttpStatusCode.BadRequest, false), await SendAsync(Hook(id1 + 3, bank.AccountNo, "in", 10.5m, null), issued.Key));
        Assert.Equal((HttpStatusCode.BadRequest, false), await SendAsync(Hook(id1 + 4, bank.AccountNo, "sideways", 1_000m, null), issued.Key));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM pay.BankStatementLine WHERE BankAccountId = @id", new { id = other.Id }));
        var events = await accountant.OkAsync(accountant.GetAsync<List<BankWebhookEventDto>>($"/api/bank-connections/{conn.Id}/webhook-events"));
        Assert.Equal(["REJECTED", "REJECTED", "REJECTED", "ACCEPTED", "DUPLICATE", "ACCEPTED"], events.Select(e => e.Status));
        Assert.True(events[5].Matched);
        Assert.Equal(events[5].StatementLineId, events[4].StatementLineId);

        // the catch-up fetch through the SePay API skips both webhook lines (same SePay id) and adds only the missed one
        var d = $"{Today:yyyy-MM-dd}";
        f.Bank.SePayTransactions.Enqueue(new { id = id1.ToString(), bank_brand_name = "Vietcombank", account_number = bank.AccountNo, transaction_date = $"{d} 10:15:00",
            amount_out = "0.00", amount_in = "2500000.00", accumulated = "2500000.00", transaction_content = "CK thanh toan", reference_number = reference, code = (string?)null, sub_account = (string?)null });
        f.Bank.SePayTransactions.Enqueue(new { id = id2.ToString(), bank_brand_name = "Vietcombank", account_number = bank.AccountNo, transaction_date = $"{d} 11:00:00",
            amount_out = "22000.00", amount_in = "0.00", accumulated = "2478000.00", transaction_content = "Phi SMS", reference_number = (string?)null, code = (string?)null, sub_account = (string?)null });
        var missed = (id1 + 10).ToString();
        f.Bank.SePayTransactions.Enqueue(new { id = missed, bank_brand_name = "Vietcombank", account_number = bank.AccountNo, transaction_date = $"{d} 12:00:00",
            amount_out = "0.00", amount_in = "700000.00", accumulated = "3178000.00", transaction_content = "Tam ung", reference_number = TestData.Unique("FT"), code = (string?)null, sub_account = (string?)null });
        f.Bank.SePayThrottle = 1; // SePay asks to wait once: the fetch waits and retries
        var run = await accountant.OkAsync(accountant.PostAsync<BankConnectionRunDto>($"/api/bank-connections/{conn.Id}/sync", null));
        Assert.Equal(("OK", 1, 2), (run.Status, run.LineCount, run.Duplicates));
        var call = f.Bank.Calls.Last(c => c.Url.Contains("my.sepay.vn"));
        Assert.Equal("Bearer sepay-api-token-test", call.Authorization);
        Assert.Contains($"account_number={bank.AccountNo}", call.Url);
        Assert.Equal(missed, await db.ExecuteScalarAsync<string>("SELECT ExternalId FROM pay.BankStatementLine WHERE StatementId = @s", new { s = run.StatementId }));

        // the webhook arriving late for the missed one is a duplicate; revoking the key stops webhooks at once
        Assert.Equal((HttpStatusCode.OK, true), await SendAsync(Hook(id1 + 10, bank.AccountNo, "in", 700_000m, null), issued.Key));
        Assert.Equal(3, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM pay.BankStatementLine WHERE BankAccountId = @id", new { id = bank.Id }));
        var revoked = await admin.OkAsync(admin.DeleteAsync<BankConnectionDto>($"/api/bank-connections/{conn.Id}/webhook-key"));
        Assert.False(revoked.HasWebhookKey);
        Assert.Equal((HttpStatusCode.Unauthorized, false), await SendAsync(Hook(id1 + 20, bank.AccountNo, "in", 1_000m, null), issued.Key));
    }

    /// <summary>Posts a body to an HMAC webhook URL, signed as SePay does: sha256=hex(HMAC-SHA256(secret, "{timestamp}.{raw body}")).</summary>
    private async Task<(HttpStatusCode Status, bool Success)> SendSignedAsync(string path, string rawBody, string mediaType, string? secret,
        long? timestamp = null, string? sentBody = null, string? apikey = null)
    {
        using var http = f.CreateClient();
        using var req = new HttpRequestMessage(HttpMethod.Post, path);
        var ts = (timestamp ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds()).ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (secret is not null)
        {
            var mac = System.Security.Cryptography.HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{ts}.{rawBody}"));
            req.Headers.TryAddWithoutValidation("X-SePay-Signature", "sha256=" + Convert.ToHexString(mac).ToLowerInvariant());
            req.Headers.TryAddWithoutValidation("X-SePay-Timestamp", ts);
        }
        if (apikey is not null) req.Headers.TryAddWithoutValidation("Authorization", $"Apikey {apikey}");
        req.Content = new StringContent(sentBody ?? rawBody, Encoding.UTF8, mediaType);
        var res = await http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (secret is not null) Assert.DoesNotContain(secret, text);
        using var doc = JsonDocument.Parse(text);
        return (res.StatusCode, doc.RootElement.GetProperty("success").GetBoolean());
    }

    [Fact]
    public async Task Hmac_webhooks_verify_SePay_signature_over_the_raw_body_within_five_minutes()
    {
        var admin = await f.LoginAsync();
        var accountant = await Fin.AccountantAsync(f, admin);
        var bank = await Fin.BankAsync(accountant, 0m);
        var conn = await SePayConnectionAsync(admin, bank.Id);

        // an unknown authentication is refused; HMAC returns the secret once and the connection's own URL
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<WebhookKeyIssued>($"/api/bank-connections/{conn.Id}/webhook-key", new { auth = "OAUTH2" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.PostAsync<WebhookKeyIssued>($"/api/bank-connections/{conn.Id}/webhook-key", new { auth = "HMAC" })).Status);
        var issued = await admin.OkAsync(admin.PostAsync<WebhookKeyIssued>($"/api/bank-connections/{conn.Id}/webhook-key", new { auth = "hmac" }));
        Assert.Equal(SePay.AuthHmac, issued.Auth);
        Assert.StartsWith(SePay.HmacSecretPrefix, issued.Key);
        Assert.StartsWith("/api/integrations/sepay/webhook/", issued.Path);
        var hookId = issued.Path[(issued.Path.LastIndexOf('/') + 1)..];
        Assert.Equal(22, hookId.Length);
        var shown = await accountant.OkAsync(accountant.GetAsync<BankConnectionDto>($"/api/bank-connections/{conn.Id}"));
        Assert.Equal((true, issued.Hint, SePay.AuthHmac), (shown.HasWebhookKey, shown.WebhookKeyHint, shown.WebhookAuth));
        await using var db = f.OpenDb();
        var stored = await db.QuerySingleAsync<(byte[] Hash, string Secret, string Auth)>(
            "SELECT WebhookKeyHash AS Hash, WebhookSecretEncrypted AS Secret, WebhookAuth AS Auth FROM pay.BankConnection WHERE Id = @id", new { id = conn.Id });
        Assert.Equal(SePay.Hash(hookId), stored.Hash);
        Assert.DoesNotContain(issued.Key, stored.Secret); // encrypted, never plain
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE AfterJson LIKE @k OR BeforeJson LIKE @k", new { k = $"%{issued.Key}%" }));

        var id1 = Random.Shared.NextInt64(1_000_000, 9_000_000_000);
        var json = JsonSerializer.Serialize(Hook(id1, bank.AccountNo, "in", 1_200_000m, TestData.Unique("FT")));
        int Lines() => db.ExecuteScalar<int>("SELECT COUNT(*) FROM pay.BankStatementLine WHERE BankAccountId = @id", new { id = bank.Id });

        // unsigned, wrong secret, body changed after signing, signed 10 minutes ago, malformed signature: 401, nothing stored, written to the history
        Assert.Equal((HttpStatusCode.Unauthorized, false), await SendSignedAsync(issued.Path, json, "application/json", null));
        Assert.Equal((HttpStatusCode.Unauthorized, false), await SendSignedAsync(issued.Path, json, "application/json", SePay.HmacSecretPrefix + "wrong-secret-0000000000000000000000"));
        Assert.Equal((HttpStatusCode.Unauthorized, false), await SendSignedAsync(issued.Path, json, "application/json", issued.Key,
            sentBody: json.Replace("1200000", "9200000")));
        Assert.Equal((HttpStatusCode.Unauthorized, false), await SendSignedAsync(issued.Path, json, "application/json", issued.Key,
            timestamp: DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeSeconds()));
        Assert.Equal(0, Lines());
        var rejected = await accountant.OkAsync(accountant.GetAsync<List<BankWebhookEventDto>>($"/api/bank-connections/{conn.Id}/webhook-events"));
        Assert.Equal(4, rejected.Count);
        Assert.All(rejected, e => Assert.Equal("REJECTED", e.Status));
        Assert.Contains(rejected, e => e.Message!.Contains("không khớp"));
        Assert.Contains(rejected, e => e.Message!.Contains("hết hạn"));

        // the URL id is not a credential: used as an API key on the shared endpoint, or with an unknown id, it is refused
        Assert.Equal((HttpStatusCode.Unauthorized, false), await SendAsync(Hook(id1, bank.AccountNo, "in", 1_200_000m, null), hookId));
        Assert.Equal((HttpStatusCode.Unauthorized, false), await SendSignedAsync("/api/integrations/sepay/webhook/AAAAAAAAAAAAAAAAAAAAAA", json, "application/json", issued.Key));
        Assert.Equal((HttpStatusCode.Unauthorized, false), await SendSignedAsync("/api/integrations/sepay/webhook/short", json, "application/json", issued.Key));

        // signed JSON: accepted; the same signed request replayed: a duplicate, no second line
        Assert.Equal((HttpStatusCode.OK, true), await SendSignedAsync(issued.Path, json, "application/json", issued.Key));
        Assert.Equal((HttpStatusCode.OK, true), await SendSignedAsync(issued.Path, json, "application/json", issued.Key));
        Assert.Equal(1, Lines());
        // signed form body (SePay signs the form-encoded string as sent)
        var form = $"id={id1 + 1}&gateway=Vietcombank&transactionDate={Uri.EscapeDataString($"{Today:yyyy-MM-dd} 11:00:00")}&accountNumber={bank.AccountNo}" +
                   "&subAccount=&code=&content=Phi+SMS&transferType=out&description=Phi+SMS&transferAmount=11000&accumulated=0&referenceCode=";
        Assert.Equal((HttpStatusCode.OK, true), await SendSignedAsync(issued.Path, form, "application/x-www-form-urlencoded", issued.Key));
        Assert.Equal(2, Lines());

        // switching the connection to an API key retires the HMAC URL at once
        var apiKey = await admin.OkAsync(admin.PostAsync<WebhookKeyIssued>($"/api/bank-connections/{conn.Id}/webhook-key", null));
        Assert.Equal((SePay.AuthApiKey, "/api/integrations/sepay/webhook"), (apiKey.Auth, apiKey.Path));
        Assert.Null(await db.ExecuteScalarAsync<string>("SELECT WebhookSecretEncrypted FROM pay.BankConnection WHERE Id = @id", new { id = conn.Id }));
        var json3 = JsonSerializer.Serialize(Hook(id1 + 2, bank.AccountNo, "in", 5_000m, null));
        Assert.Equal((HttpStatusCode.Unauthorized, false), await SendSignedAsync(issued.Path, json3, "application/json", issued.Key));
        Assert.Equal((HttpStatusCode.OK, true), await SendAsync(Hook(id1 + 2, bank.AccountNo, "in", 5_000m, null), apiKey.Key));
        Assert.Equal(3, Lines());
    }

    [Fact]
    public async Task A_paused_connection_refuses_webhooks_and_SePay_needs_a_VND_account()
    {
        var admin = await f.LoginAsync();
        var accountant = await Fin.AccountantAsync(f, admin);
        var bank = await Fin.BankAsync(accountant, 0m);
        var conn = await SePayConnectionAsync(admin, bank.Id);
        var key = (await admin.OkAsync(admin.PostAsync<WebhookKeyIssued>($"/api/bank-connections/{conn.Id}/webhook-key", null))).Key;
        // a new key replaces the old one
        var key2 = (await admin.OkAsync(admin.PostAsync<WebhookKeyIssued>($"/api/bank-connections/{conn.Id}/webhook-key", null))).Key;
        Assert.NotEqual(key, key2);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(Hook(77, bank.AccountNo, "in", 1_000m, null), key)).Status);

        var fresh = await admin.OkAsync(admin.GetAsync<BankConnectionDto>($"/api/bank-connections/{conn.Id}"));
        await admin.OkAsync(admin.PostAsync<BankConnectionDto>("/api/bank-connections", new
        {
            bankAccountId = bank.Id, providerCode = "SEPAY", baseUrl = (string?)null, clientId = (string?)null, secret = (string?)null,
            syncIntervalMinutes = (int?)null, lookbackDays = 3, isActive = false, rowVersion = fresh.RowVersion,
        }));
        Assert.Equal((HttpStatusCode.Conflict, false), await SendAsync(Hook(78, bank.AccountNo, "in", 1_000m, null), key2));

        // switching the connection to another provider drops the webhook key
        fresh = await admin.OkAsync(admin.GetAsync<BankConnectionDto>($"/api/bank-connections/{conn.Id}"));
        var switched = await admin.OkAsync(admin.PostAsync<BankConnectionDto>("/api/bank-connections", new
        {
            bankAccountId = bank.Id, providerCode = "CONBASE_JSON", baseUrl = (string?)"https://bank-gateway.example.vn/v1", clientId = (string?)null,
            secret = (string?)"another-secret", syncIntervalMinutes = (int?)null, lookbackDays = 3, isActive = true, rowVersion = fresh.RowVersion,
        }));
        Assert.False(switched.HasWebhookKey);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(Hook(79, bank.AccountNo, "in", 1_000m, null), key2)).Status);
        Assert.Equal("WEBHOOK_NOT_SUPPORTED", (await admin.PostAsync<WebhookKeyIssued>($"/api/bank-connections/{conn.Id}/webhook-key", null)).Error!.Code);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("Bearer cbsp_aaaaaaaaaaaaaaaaaaaaaaaa", null)]
    [InlineData("Apikey short", null)]
    [InlineData("apikey cbsp_aaaaaaaaaaaaaaaaaaaaaaaa", "cbsp_aaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("  Apikey   cbsp_aaaaaaaaaaaaaaaaaaaaaaaa ", "cbsp_aaaaaaaaaaaaaaaaaaaaaaaa")]
    public void Webhook_key_is_read_only_from_an_Apikey_header(string? header, string? key) => Assert.Equal(key, SePay.KeyFromHeader(header));

    [Fact]
    public void Webhook_body_is_checked_and_becomes_one_line_with_the_SePay_id()
    {
        Dictionary<string, string?> F(params (string, string?)[] kv) => kv.ToDictionary(x => x.Item1, x => x.Item2);
        var ok = SePay.ParseWebhook(F(("id", "92704"), ("transactionDate", "2024-07-02 11:08:33"), ("accountNumber", "1017588888"), ("transferType", "in"),
            ("transferAmount", "5000000"), ("content", "SEVN63 chuyen tien"), ("description", "NGUYEN VAN A chuyen tien"), ("referenceCode", "FT24012345678"),
            ("accumulated", "105000000")));
        Assert.Null(ok.Error);
        Assert.Equal((new DateOnly(2024, 7, 2), "IN", 5_000_000m, "FT24012345678", "92704", 105_000_000m),
            (ok.Line!.TxnDate, ok.Line.Direction, ok.Line.Amount, ok.Line.Reference, ok.Line.ExternalId, ok.Line.Balance));
        Assert.Equal("SEVN63 chuyen tien | NGUYEN VAN A chuyen tien", ok.Line.Description);
        Assert.Equal("1017588888", ok.AccountNumber);
        Assert.NotNull(SePay.ParseWebhook(F(("id", "-1"), ("transactionDate", "2024-07-02 11:08:33"), ("transferType", "in"), ("transferAmount", "1"))).Error);
        Assert.NotNull(SePay.ParseWebhook(F(("id", "1"), ("transactionDate", "02/07/2024"), ("transferType", "in"), ("transferAmount", "1"))).Error);
        Assert.NotNull(SePay.ParseWebhook(F(("id", "1"), ("transactionDate", "2024-07-02"), ("transferType", "in"), ("transferAmount", "0"))).Error);
        Assert.NotNull(SePay.ParseWebhook(F(("id", "1"), ("transactionDate", "2024-07-02"), ("transferType", "in"), ("transferAmount", "1.5"))).Error);
        Assert.Equal("OUT", SePay.ParseWebhook(F(("id", "1"), ("transactionDate", "2024-07-02"), ("transferType", "OUT"), ("transferAmount", "1000"))).Line!.Direction);
        Assert.True(SePay.ForAccount("0071000888888", null, "0071 000 888 888") || SePay.ForAccount("0071000888888", null, "0071000888888"));
        Assert.True(SePay.ForAccount("0071000888888", "VA123456", "VA123456"));
        Assert.False(SePay.ForAccount("0071000888888", null, "0071000999999"));
    }
}
