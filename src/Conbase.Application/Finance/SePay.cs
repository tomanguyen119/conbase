using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Conbase.Application.Abstractions;
using Conbase.Shared;

namespace Conbase.Application.Finance;

/// <summary>SePay (sepay.vn): one gateway for many Vietnamese banks; VND only. The provider code of a <see cref="IBankApiConnector"/>.</summary>
public static class SePay
{
    public const string ProviderCode = "SEPAY";
    /// <summary>Prefix of the webhook keys Conbase generates (recognisable in a secret scanner; not a secret itself).</summary>
    public const string KeyPrefix = "cbsp_";

    /// <summary>A new random webhook key (256 bits, base64url) and its SHA-256 hash; only the hash is stored.</summary>
    public static (string Key, byte[] Hash, string Hint) NewWebhookKey()
    {
        var key = KeyPrefix + Base64Url(RandomNumberGenerator.GetBytes(32));
        return (key, Hash(key), key[^4..]);
    }

    /// <summary>
    /// SHA-256 of the key. A plain (unsalted, fast) hash is right here: the key is 256 random bits, so it cannot be guessed from its hash, and the
    /// hash must be looked up directly to find the connection.
    /// </summary>
    public static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

    /// <summary>The key of an "Authorization: Apikey &lt;key&gt;" header (scheme case-insensitive), or null.</summary>
    public static string? KeyFromHeader(string? authorization)
    {
        if (string.IsNullOrWhiteSpace(authorization)) return null;
        var parts = authorization.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || !parts[0].Equals("Apikey", StringComparison.OrdinalIgnoreCase)) return null;
        var key = parts[1];
        return key.Length is >= 20 and <= 200 && key.All(c => c is > ' ' and < (char)127) ? key : null;
    }

    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// One webhook body (JSON or form fields, values as text) checked and turned into a statement line. Errors are messages for the webhook history,
    /// never the body. <c>id</c>, <c>transactionDate</c> (yyyy-MM-dd HH:mm:ss, Vietnam time – the date part is kept), <c>transferType</c> in / out and
    /// <c>transferAmount</c> (&gt; 0, whole dong) are required; <c>referenceCode</c> is the bank's reference; <c>content</c> / <c>description</c> the
    /// transfer text. The line's gateway id is the SePay id, so the same transaction is stored once whether it came by webhook or by the API.
    /// </summary>
    public static (StatementLineDraft? Line, string? AccountNumber, string? SubAccount, string? Error) ParseWebhook(IReadOnlyDictionary<string, string?> f)
    {
        string? Get(string name) => f.TryGetValue(name, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
        var id = Get("id");
        if (id is null || !long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n <= 0) return (null, null, null, "Thiếu hoặc sai mã giao dịch SePay (id).");
        if (!TryDate(Get("transactionDate"), out var date)) return (null, null, null, "Thiếu hoặc sai ngày giao dịch (transactionDate).");
        var direction = Get("transferType")?.ToLowerInvariant() switch { "in" => "IN", "out" => "OUT", _ => null };
        if (direction is null) return (null, null, null, "Chiều tiền (transferType) phải là in hoặc out.");
        if (!TryAmount(Get("transferAmount"), out var amount)) return (null, null, null, "Số tiền (transferAmount) phải > 0 và tính bằng đồng.");
        var line = new StatementLineDraft(1, date, direction, amount, Clip(Get("referenceCode"), 100), Clip(Text(Get("content"), Get("description")), 1000),
            null, null, TryAmount(Get("accumulated"), out var acc, allowZero: true) ? acc : null, n.ToString(CultureInfo.InvariantCulture));
        return (line, Get("accountNumber"), Get("subAccount"), null);
    }

    /// <summary>The transfer text: the full bank description, with the customer's content in front when the description does not contain it.</summary>
    internal static string? Text(string? content, string? description) =>
        content is null ? description
        : description is null || description.Contains(content, StringComparison.OrdinalIgnoreCase) ? description ?? content
        : $"{content} | {description}";

    public static bool TryDate(string? s, out DateOnly date)
    {
        date = default;
        if (s is null || s.Length < 10) return false;
        return DateOnly.TryParseExact(s[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    public static bool TryAmount(string? s, out decimal amount, bool allowZero = false)
    {
        amount = 0;
        if (s is null || !decimal.TryParse(s, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var a)) return false;
        if (a != decimal.Round(a, 0) || Math.Abs(a) > 999_999_999_999_999m || (allowZero ? a < 0 : a <= 0)) return false;
        amount = a;
        return true;
    }

    internal static string? Clip(string? s, int max) => string.IsNullOrEmpty(s) ? null : s.Length <= max ? s : s[..max];

    /// <summary>The webhook is for this Conbase account: its account number, or its virtual (sub) account, is the account's number.</summary>
    public static bool ForAccount(string? accountNumber, string? subAccount, string conbaseAccountNo) =>
        (accountNumber is not null && Mt940Parser.SameAccount(accountNumber, conbaseAccountNo))
        || (subAccount is not null && Mt940Parser.SameAccount(subAccount, conbaseAccountNo));
}

// ------------------------------------------------------------------ webhook
public sealed record WebhookConnection(long Id, long TenantId, long CompanyId, long BankAccountId, string ProviderCode, bool IsActive);

public sealed record BankWebhookEventDto(long Id, DateTime ReceivedAt, string Status, string? ExternalId, DateOnly? TxnDate, string? Direction, decimal? Amount,
    string? Reference, long? StatementLineId, long? StatementId, bool Matched, string? Message);

public sealed record BankWebhookEventNew(long TenantId, long ConnectionId, DateTime ReceivedAt, string Status, string? ExternalId, DateOnly? TxnDate,
    string? Direction, decimal? Amount, string? Reference, long? StatementLineId, bool Matched, string? Message, string? RemoteIp);

/// <summary>What the webhook endpoint answers: HTTP status, SePay's <c>success</c> flag, and a short message (no data of the tenant).</summary>
public sealed record WebhookReply(int StatusCode, bool Success, string Message);

/// <summary>
/// SePay webhook (POST /api/integrations/sepay/webhook, no user session). The sender is authenticated by the connection's webhook key
/// ("Authorization: Apikey &lt;key&gt;"): the key's hash finds the connection, and the connection – never the body – decides the tenant, company and bank
/// account. The body must be for that account (account number or virtual account), in VND. Each transaction is stored once (SePay id), appended to
/// the account's webhook statement of the day and matched at once, exactly like an imported line: a webhook never creates money. Every webhook for a
/// known connection is written to its history (accepted / duplicate / rejected); the request body and the key are never stored or logged.
/// </summary>
public sealed class SePayWebhookService(IBankConnectionRepository connections, BankStatementService statements, SystemActor system, IDbSession db,
    IClock clock)
{
    public async Task<WebhookReply> ReceiveAsync(string? authorization, IReadOnlyDictionary<string, string?> fields, string? remoteIp)
    {
        var key = SePay.KeyFromHeader(authorization);
        if (key is null) return new WebhookReply(401, false, "Thiếu khóa webhook (Authorization: Apikey …).");
        var conn = await connections.ByWebhookKeyAsync(SePay.Hash(key));
        if (conn is null || conn.ProviderCode != SePay.ProviderCode) return new WebhookReply(401, false, "Khóa webhook không hợp lệ.");
        system.ActFor(conn.TenantId, conn.CompanyId);
        var now = clock.UtcNow;
        var ip = SePay.Clip(remoteIp, 45);

        async Task<WebhookReply> Reject(int status, string message, StatementLineDraft? l = null)
        {
            await connections.InsertWebhookEventAsync(new BankWebhookEventNew(conn.TenantId, conn.Id, now, "REJECTED", l?.ExternalId, l?.TxnDate, l?.Direction,
                l?.Amount, l?.Reference, null, false, message, ip));
            await connections.TouchWebhookAsync(conn.Id, now);
            return new WebhookReply(status, false, message);
        }

        if (!conn.IsActive) return await Reject(409, "Kết nối đang tạm dừng trong Conbase.");
        var (line, accountNumber, subAccount, error) = SePay.ParseWebhook(fields);
        if (line is null) return await Reject(400, error!);
        BankAccountRow account;
        try { account = await statements.AccountAsync(conn.BankAccountId); }
        catch (NotFoundException) { return await Reject(409, "Tài khoản ngân hàng của kết nối không còn trong Conbase.", line); }
        if (account.Status != "ACTIVE") return await Reject(409, "Tài khoản ngân hàng đã ngừng dùng trong Conbase.", line);
        if (!account.CurrencyCode.Equals("VND", StringComparison.OrdinalIgnoreCase)) return await Reject(422, "SePay chỉ hỗ trợ tài khoản VND.", line);
        if (!SePay.ForAccount(accountNumber, subAccount, account.AccountNo))
            return await Reject(422, "Giao dịch thuộc tài khoản khác tài khoản của kết nối.", line);
        if (line.TxnDate > clock.Today.AddDays(1)) return await Reject(422, "Ngày giao dịch ở tương lai.", line);
        if (line.TxnDate < account.OpeningDate) return await Reject(422, "Ngày giao dịch trước ngày mở tài khoản trong Conbase.", line);

        var (status, lineId, matched) = await db.InTransactionAsync(async () =>
        {
            var r = await statements.AppendWebhookLineAsync(account, line, "SePay");
            await connections.InsertWebhookEventAsync(new BankWebhookEventNew(conn.TenantId, conn.Id, now, r.Status, line.ExternalId, line.TxnDate,
                line.Direction, line.Amount, line.Reference, r.LineId, r.Matched,
                r.Status == "DUPLICATE" ? "Giao dịch đã có trong sao kê – bỏ qua." : r.Matched ? "Đã ghi và tự ghép với giao dịch trong Conbase." : "Đã ghi vào sao kê, chờ ghép.",
                ip));
            await connections.TouchWebhookAsync(conn.Id, now);
            return r;
        });
        return new WebhookReply(200, true, status == "DUPLICATE" ? "duplicate" : matched ? "matched" : "stored");
    }
}
