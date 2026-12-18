using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Ai;
using Conbase.Application.Security;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

// ------------------------------------------------------------------ connector contract (one implementation per bank / gateway)
/// <param name="AccountNo">The Conbase bank account number; the connector must return this account only.</param>
public sealed record BankApiRequest(string? BaseUrl, string AccountNo, string CurrencyCode, string? ClientId, string? Secret, DateOnly From, DateOnly To);
/// <param name="Balance">The bank's balance after the transaction, when the API gives it.</param>
/// <param name="ExternalId">The gateway's id of the transaction, when it has one (SePay): the line is then stored once per id.</param>
public sealed record BankApiTransaction(DateOnly Date, string Direction, decimal Amount, string? Reference, string? Description, string? CounterpartyName,
    string? CounterpartyAccount, decimal? Balance, string? ExternalId = null);
public sealed record BankApiResult(string? AccountNo, string? Currency, IReadOnlyList<BankApiTransaction> Items);

/// <summary>A failure the user can act on (network, refused credentials, bad data). The message never contains the secret or the response body.</summary>
public sealed class BankApiException(string message) : Exception(message);

/// <summary>
/// A way to read an account's transactions from a bank (direct bank API, a bank-to-business gateway, or an in-house adapter). Implementations live
/// in Infrastructure and are registered in DI; the code is stored on the connection. Implementations must send requests through the outbound guard
/// (named HttpClient with OutboundGuard), never log the secret, and return only the requested account and period.
/// </summary>
public interface IBankApiConnector
{
    string Code { get; }
    string Name { get; }
    string Description { get; }
    bool NeedsBaseUrl { get; }
    bool NeedsSecret { get; }
    bool UsesClientId { get; }
    Task<BankApiResult> FetchAsync(BankApiRequest request, CancellationToken ct = default);
}

// ------------------------------------------------------------------ DTOs
public sealed record BankProviderDto(string Code, string Name, string Description, bool NeedsBaseUrl, bool NeedsSecret, bool UsesClientId);

public sealed record BankConnectionDto(long Id, long BankAccountId, string BankAccountCode, string BankName, string AccountNo, string ProviderCode,
    string? BaseUrl, string? ClientId, bool HasSecret, int? SyncIntervalMinutes, int LookbackDays, bool IsActive, DateTime? LastSyncAt,
    string? LastSyncStatus, string? LastSyncMessage, string RowVersion, bool HasWebhookKey = false, string? WebhookKeyHint = null,
    DateTime? WebhookKeyCreatedAt = null, DateTime? LastWebhookAt = null, string? WebhookAuth = null)
{
    public string? ProviderName { get; init; }
    /// <summary>Masked; the secret itself is never returned.</summary>
    public string? SecretHint => HasSecret ? "••••••••" : null;
}

/// <summary>Secret is write-only: null keeps the stored one (it must be entered again when the server address changes).</summary>
public sealed record BankConnectionInput(long BankAccountId, string? ProviderCode, string? BaseUrl, string? ClientId, string? Secret,
    int? SyncIntervalMinutes, int? LookbackDays, bool IsActive, string? RowVersion);

public sealed record BankConnectionRunDto(long Id, string TriggerKind, DateTime StartedAt, DateTime? FinishedAt, string Status, DateOnly FromDate,
    DateOnly ToDate, int LineCount, int Duplicates, int Matched, long? StatementId, string? Message, string? CreatedByName);

// persistence
public sealed record BankConnectionRow(long Id, long TenantId, long CompanyId, long BankAccountId, string ProviderCode, string? BaseUrl, string? ClientId,
    string? SecretEncrypted, int? SyncIntervalMinutes, int LookbackDays, bool IsActive, byte[] RowVersion);
public sealed record DueBankConnection(long Id, long TenantId, long CompanyId);

public interface IBankConnectionRepository
{
    Task<IReadOnlyList<BankConnectionDto>> ListAsync(long tenantId, long companyId);
    Task<BankConnectionDto?> GetAsync(long tenantId, long id);
    Task<BankConnectionRow?> RowAsync(long tenantId, long id, bool forUpdate = false);
    Task<BankConnectionRow?> ByAccountAsync(long tenantId, long bankAccountId, bool forUpdate = false);
    Task<long> InsertAsync(long tenantId, long companyId, BankConnectionInput i, string providerCode, string? secretEncrypted, int lookbackDays, long userId);
    /// <summary>Optimistic: false when the row changed. <paramref name="secretEncrypted"/> null keeps the stored secret.</summary>
    Task<bool> UpdateAsync(long id, BankConnectionInput i, string providerCode, string? secretEncrypted, int lookbackDays, byte[] rowVersion, long userId);
    Task<IReadOnlyList<BankConnectionRunDto>> RunsAsync(long connectionId, int take);
    Task<long> StartRunAsync(long tenantId, long connectionId, string trigger, DateTime startedAt, DateOnly from, DateOnly to, long userId);
    Task FinishRunAsync(long runId, DateTime finishedAt, string status, int lines, int duplicates, int matched, long? statementId, string? message);
    Task SetLastSyncAsync(long id, DateTime at, string status, string? message);
    /// <summary>Last day already covered by a statement of the account (null when none).</summary>
    Task<DateOnly?> LastStatementDateAsync(long bankAccountId);
    /// <summary>Active connections with a schedule whose interval has elapsed (all tenants; for the scheduler).</summary>
    Task<IReadOnlyList<DueBankConnection>> DueAsync(DateTime utcNow);
    /// <summary>The connection whose webhook key has this SHA-256 hash (all tenants: the key is the sender's only identity).</summary>
    Task<WebhookConnection?> ByWebhookKeyAsync(byte[] keyHash);
    /// <summary>
    /// Stores a new webhook key hash (API key) or URL-id hash + encrypted secret (HMAC), replacing the old one; or clears it (hash null).
    /// </summary>
    Task SetWebhookKeyAsync(long id, byte[]? keyHash, string? hint, DateTime? createdAt, long userId, string? auth = null, string? secretEncrypted = null);
    Task TouchWebhookAsync(long id, DateTime at);
    Task InsertWebhookEventAsync(BankWebhookEventNew e);
    Task<IReadOnlyList<BankWebhookEventDto>> WebhookEventsAsync(long connectionId, int take);
}

/// <summary>
/// The webhook credential, returned ONCE when generated. API key: <c>Key</c> is the key (only its hash is kept), <c>Path</c> the shared endpoint.
/// HMAC: <c>Key</c> is the Secret Key to paste into SePay (kept encrypted), <c>Path</c> the connection's own endpoint.
/// </summary>
public sealed record WebhookKeyIssued(string Key, string Hint, string Path, string Auth = SePay.AuthApiKey);

/// <summary>Which authentication SePay will use: APIKEY (default) or HMAC (HMAC-SHA256 signature, recommended by SePay).</summary>
public sealed record WebhookKeyInput(string? Auth);

/// <summary>
/// Bank connections (kết nối API ngân hàng): one per bank account, using one of the registered <see cref="IBankApiConnector"/>s. A fetch (manual or
/// scheduled) reads the period since the last statement (minus <c>LookbackDays</c> to catch late postings, at most <see cref="MaxDays"/> days),
/// checks the data (account, currency, period, whole-dong amounts) and imports it exactly like a statement file: already-imported lines are skipped,
/// the rest are stored as a statement of format API and matched at once. A fetch never creates money (documents do) and never changes a matched line.
/// Configuring needs pay.bank.manage + core.integration.manage; fetching pay.bank.manage; reading pay.bank.view. The secret is stored encrypted,
/// is write-only and is bound to the server address. Every change and every fetch is audited / recorded in the run history.
/// </summary>
public sealed class BankConnectionService(IBankConnectionRepository repo, IEnumerable<IBankApiConnector> connectors, BankStatementService statements,
    IFinanceRepository finance, ISecretProtector secrets, OutboundOptions outbound, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit, IClock clock, SystemActor system)
{
    public const int MaxDays = 92, FirstFetchDays = 30, MaxLines = 5000;
    private const string Entity = "pay.BankConnection";

    public async Task<IReadOnlyList<BankProviderDto>> ProvidersAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankView);
        return connectors.Select(c => new BankProviderDto(c.Code, c.Name, c.Description, c.NeedsBaseUrl, c.NeedsSecret, c.UsesClientId)).ToList();
    }

    public async Task<IReadOnlyList<BankConnectionDto>> ListAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankView);
        return (await repo.ListAsync(me.TenantId, me.CompanyId)).Select(Named).ToList();
    }

    public async Task<BankConnectionDto> GetAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankView);
        await RowAsync(id);
        return Named((await repo.GetAsync(me.TenantId, id))!);
    }

    public async Task<IReadOnlyList<BankConnectionRunDto>> RunsAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankView);
        await RowAsync(id);
        return await repo.RunsAsync(id, 50);
    }

    /// <summary>Creates the account's connection or updates it (one per account).</summary>
    public async Task<BankConnectionDto> SaveAsync(BankConnectionInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankManage);
        await authz.EnsurePermissionAsync(Permissions.Core.IntegrationManage);
        var account = await finance.BankAccountAsync(me.TenantId, input.BankAccountId);
        if (account is null || account.CompanyId != me.CompanyId) throw ValidationException.For("bankAccountId", "Tài khoản ngân hàng không hợp lệ.");
        if (account.AccountType != "BANK") throw ValidationException.For("bankAccountId", "Chỉ kết nối được tài khoản ngân hàng (không phải quỹ tiền mặt).");
        var code = AdminService.Required(input.ProviderCode, "providerCode", 30).ToUpperInvariant();
        var provider = connectors.FirstOrDefault(c => c.Code == code) ?? throw ValidationException.For("providerCode", "Kiểu kết nối không hợp lệ.");
        if (code == SePay.ProviderCode && !account.CurrencyCode.Equals("VND", StringComparison.OrdinalIgnoreCase))
            throw ValidationException.For("providerCode", "SePay chỉ hỗ trợ tài khoản VND.");
        var baseUrl = provider.NeedsBaseUrl ? OutboundPolicy.ValidateBaseUrl(AdminService.Required(input.BaseUrl, "baseUrl", 500), "baseUrl", outbound) : null;
        var clientId = provider.UsesClientId ? AdminService.Optional(input.ClientId, "clientId", 200) : null;
        var secret = string.IsNullOrEmpty(input.Secret) ? null : input.Secret.Trim();
        if (secret is { Length: > 1000 }) throw ValidationException.For("secret", "Tối đa 1000 ký tự.");
        if (input.SyncIntervalMinutes is { } m && m is < 60 or > 10080)
            throw ValidationException.For("syncIntervalMinutes", "Chu kỳ tự lấy từ 60 phút đến 7 ngày (để trống = chỉ lấy thủ công).");
        var lookback = input.LookbackDays ?? 3;
        if (lookback is < 0 or > 31) throw ValidationException.For("lookbackDays", "Số ngày lấy lùi từ 0 đến 31.");
        var clean = input with { ProviderCode = code, BaseUrl = baseUrl, ClientId = clientId, Secret = null };
        var safe = new { account.AccountCode, code, baseUrl, clientId, input.SyncIntervalMinutes, lookback, input.IsActive };
        var id = await db.InTransactionAsync(async () =>
        {
            var existing = await repo.ByAccountAsync(me.TenantId, input.BankAccountId, forUpdate: true);
            if (existing is null)
            {
                if (provider.NeedsSecret && secret is null) throw ValidationException.For("secret", "Trường bắt buộc.");
                var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, clean, code, secret is null ? null : secrets.Protect(secret), lookback, me.UserId);
                await audit.WriteAsync("CREATE", Entity, newId, null, safe);
                return newId;
            }
            var audienceChanged = OutboundPolicy.CredentialAudience(existing.BaseUrl, existing.ProviderCode) != OutboundPolicy.CredentialAudience(baseUrl, code)
                                  || existing.ProviderCode != code;
            if (secret is null && provider.NeedsSecret && (existing.SecretEncrypted is null || audienceChanged))
                throw ValidationException.For("secret", "Đổi kiểu kết nối hoặc địa chỉ máy chủ cần nhập lại khóa bí mật.");
            var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
            if (!await repo.UpdateAsync(existing.Id, clean, code, secret is null ? null : secrets.Protect(secret), lookback, rv, me.UserId))
                throw new ConflictException("Kết nối đã được người khác thay đổi – tải lại trang.", "CONCURRENCY_CONFLICT");
            // a webhook key belongs to SePay: another kind of connection never accepts webhooks with it
            if (existing.ProviderCode == SePay.ProviderCode && code != SePay.ProviderCode) await repo.SetWebhookKeyAsync(existing.Id, null, null, null, me.UserId);
            await audit.WriteAsync("UPDATE", Entity, existing.Id,
                new { existing.ProviderCode, existing.BaseUrl, existing.ClientId, existing.SyncIntervalMinutes, existing.LookbackDays, existing.IsActive },
                new { safe, SecretChanged = secret is not null });
            return existing.Id;
        });
        return Named((await repo.GetAsync(me.TenantId, id))!);
    }

    public async Task<IReadOnlyList<BankWebhookEventDto>> WebhookEventsAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankView);
        await RowAsync(id);
        return await repo.WebhookEventsAsync(id, 100);
    }

    /// <summary>
    /// Generates the SePay webhook credential of a connection (replacing any previous one, which stops working at once), returned once.
    /// APIKEY: a key to paste into SePay as "API Key"; Conbase keeps only its hash. HMAC: a Secret Key to paste into SePay as "HMAC-SHA256" and a
    /// webhook URL of this connection; Conbase keeps the URL id's hash and the secret encrypted (needed to verify signatures).
    /// Needs the same rights as configuring the connection.
    /// </summary>
    public async Task<WebhookKeyIssued> GenerateWebhookKeyAsync(long id, WebhookKeyInput? input = null)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankManage);
        await authz.EnsurePermissionAsync(Permissions.Core.IntegrationManage);
        var auth = string.IsNullOrWhiteSpace(input?.Auth) ? SePay.AuthApiKey : input!.Auth!.Trim().ToUpperInvariant();
        if (auth is not (SePay.AuthApiKey or SePay.AuthHmac)) throw ValidationException.For("auth", "Kiểu xác thực phải là APIKEY hoặc HMAC.");
        var row = await RowAsync(id);
        if (row.ProviderCode != SePay.ProviderCode) throw new BusinessRuleException("WEBHOOK_NOT_SUPPORTED", "Chỉ kết nối SePay nhận giao dịch qua webhook.");
        string key, hint, path;
        byte[] hash;
        string? secretEncrypted = null;
        if (auth == SePay.AuthHmac)
        {
            var (hookId, hookHash, secret, secretHint) = SePay.NewHmacHook();
            (key, hint, hash, path) = (secret, secretHint, hookHash, $"{WebhookPath}/{hookId}");
            secretEncrypted = secrets.Protect(secret);
        }
        else
        {
            (key, hash, hint) = SePay.NewWebhookKey();
            path = WebhookPath;
        }
        await db.InTransactionAsync(async () =>
        {
            await repo.RowAsync(me.TenantId, id, forUpdate: true);
            await repo.SetWebhookKeyAsync(id, hash, hint, clock.UtcNow, me.UserId, auth, secretEncrypted);
            await audit.WriteAsync("WEBHOOK_KEY", Entity, id, null, new { hint, auth, replaced = true });
        });
        return new WebhookKeyIssued(key, hint, path, auth);
    }

    public async Task<BankConnectionDto> RevokeWebhookKeyAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankManage);
        await authz.EnsurePermissionAsync(Permissions.Core.IntegrationManage);
        await RowAsync(id);
        await db.InTransactionAsync(async () =>
        {
            await repo.RowAsync(me.TenantId, id, forUpdate: true);
            await repo.SetWebhookKeyAsync(id, null, null, null, me.UserId);
            await audit.WriteAsync("WEBHOOK_KEY_REVOKE", Entity, id, null, null);
        });
        return Named((await repo.GetAsync(me.TenantId, id))!);
    }

    /// <summary>The path of the webhook endpoint (the client puts its own origin in front).</summary>
    public const string WebhookPath = "/api/integrations/sepay/webhook";

    /// <summary>Fetches now (manual). The result – including a failure – is the run; only a missing / paused connection is an error.</summary>
    public async Task<BankConnectionRunDto> SyncAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankManage);
        var runId = await RunAsync(id, "MANUAL");
        return (await repo.RunsAsync(id, 50)).First(r => r.Id == runId);
    }

    /// <summary>Scheduled fetch of one connection, under the system identity of its company (scheduler only).</summary>
    public async Task<long> RunScheduledAsync(long id)
    {
        if (!system.Active || system.UserId != 0 || system.TenantId != me.TenantId) throw new ForbiddenException("Chỉ tác vụ hệ thống được chạy lịch lấy sao kê.");
        return await RunAsync(id, "SCHEDULE");
    }

    private async Task<long> RunAsync(long id, string trigger)
    {
        var row = await RowAsync(id);
        if (!row.IsActive) throw new BusinessRuleException("CONNECTION_INACTIVE", "Kết nối đang tạm dừng: bật kết nối trước khi lấy sao kê.");
        var provider = connectors.FirstOrDefault(c => c.Code == row.ProviderCode)
                       ?? throw new BusinessRuleException("CONNECTOR_MISSING", $"Phiên bản hệ thống này không có kiểu kết nối {row.ProviderCode}.");
        var account = await statements.AccountAsync(row.BankAccountId);
        var today = clock.Today;
        var last = await repo.LastStatementDateAsync(row.BankAccountId);
        var from = last is { } l ? l.AddDays(-row.LookbackDays) : today.AddDays(-FirstFetchDays);
        if (from < today.AddDays(-MaxDays)) from = today.AddDays(-MaxDays);
        if (from > today) from = today;
        if (from < account.OpeningDate) from = account.OpeningDate > today ? today : account.OpeningDate;
        var startedAt = clock.UtcNow;
        var runId = await repo.StartRunAsync(me.TenantId, id, trigger, startedAt, from, today, me.UserId);
        try
        {
            string? secret = null;
            if (row.SecretEncrypted is not null)
            {
                try { secret = secrets.Unprotect(row.SecretEncrypted); }
                catch (Exception e) when (e is not OperationCanceledException) { throw new BankApiException("Không giải mã được khóa bí mật đã lưu – nhập lại khóa trong cấu hình kết nối."); }
            }
            var result = await provider.FetchAsync(new BankApiRequest(row.BaseUrl, account.AccountNo, account.CurrencyCode, row.ClientId, secret, from, today));
            var lines = Check(result, account, from, today);
            var (statementId, count, duplicates, matched) = await db.InTransactionAsync(() => statements.ImportLinesAsync(account, lines,
                lines.Count > 0 && lines.All(x => x.Balance is not null), $"API {provider.Code} {from:dd/MM/yyyy}–{today:dd/MM/yyyy}", null, StatementFormat.Api, null));
            var status = statementId is null ? "NO_NEW" : "OK";
            var message = statementId is null
                ? (result.Items.Count == 0 ? "Ngân hàng không có giao dịch trong kỳ." : $"{duplicates} giao dịch đã có trong các sao kê trước.")
                : $"{count} giao dịch mới, tự ghép {matched}, bỏ qua {duplicates} đã có.";
            await repo.FinishRunAsync(runId, clock.UtcNow, status, count, duplicates, matched, statementId, message);
            await repo.SetLastSyncAsync(id, clock.UtcNow, status, message);
        }
        catch (Exception e) when (e is BankApiException or ValidationException or BusinessRuleException)
        {
            var message = e.Message.Length > 500 ? e.Message[..500] : e.Message;
            await repo.FinishRunAsync(runId, clock.UtcNow, "FAILED", 0, 0, 0, null, message);
            await repo.SetLastSyncAsync(id, clock.UtcNow, "FAILED", message);
        }
        await audit.WriteAsync("SYNC", Entity, id, null, new { runId, trigger, from, to = today });
        return runId;
    }

    /// <summary>The bank's data must be of this account and currency, inside the period, in whole dong, with a known direction.</summary>
    internal static List<StatementLineDraft> Check(BankApiResult r, BankAccountRow account, DateOnly from, DateOnly to)
    {
        if (r.AccountNo is { Length: > 0 } acc && !Mt940Parser.SameAccount(acc, account.AccountNo))
            throw new BankApiException($"Ngân hàng trả về dữ liệu của tài khoản {acc}, khác tài khoản {account.AccountNo}.");
        if (r.Currency is { Length: > 0 } cur && !cur.Equals(account.CurrencyCode, StringComparison.OrdinalIgnoreCase))
            throw new BankApiException($"Ngân hàng trả về dữ liệu bằng {cur}, tài khoản bằng {account.CurrencyCode}.");
        if (r.Items.Count > MaxLines) throw new BankApiException($"Ngân hàng trả về quá {MaxLines} giao dịch – giảm số ngày lấy lùi.");
        var lines = new List<StatementLineDraft>(r.Items.Count);
        for (var i = 0; i < r.Items.Count; i++)
        {
            var t = r.Items[i];
            var n = i + 1;
            if (t.Direction is not ("IN" or "OUT")) throw new BankApiException($"Giao dịch thứ {n}: chiều tiền không hợp lệ.");
            if (t.Amount <= 0 || t.Amount != decimal.Round(t.Amount, 0) || t.Amount > 999_999_999_999_999m)
                throw new BankApiException($"Giao dịch thứ {n}: số tiền không hợp lệ (phải > 0, tính bằng đồng).");
            if (t.Date < from || t.Date > to) throw new BankApiException($"Giao dịch thứ {n}: ngày {t.Date:dd/MM/yyyy} ngoài kỳ đã yêu cầu.");
            var balance = t.Balance is { } b && b == decimal.Round(b, 0) && Math.Abs(b) <= 999_999_999_999_999m ? b : (decimal?)null;
            lines.Add(new StatementLineDraft(n, t.Date, t.Direction, t.Amount, Clip(t.Reference, 100), Clip(t.Description, 1000), Clip(t.CounterpartyName, 255),
                Clip(t.CounterpartyAccount, 50), balance, Clip(t.ExternalId, 50)));
        }
        return lines;
    }

    private static string? Clip(string? s, int max)
    {
        var t = s?.Trim();
        return string.IsNullOrEmpty(t) ? null : t.Length <= max ? t : t[..max];
    }

    private async Task<BankConnectionRow> RowAsync(long id)
    {
        var r = await repo.RowAsync(me.TenantId, id);
        if (r is null || r.CompanyId != me.CompanyId) throw new NotFoundException("Kết nối ngân hàng", id);
        return r;
    }

    private BankConnectionDto Named(BankConnectionDto d) => d with { ProviderName = connectors.FirstOrDefault(c => c.Code == d.ProviderCode)?.Name ?? d.ProviderCode };
}
