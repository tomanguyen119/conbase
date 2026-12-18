using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

public sealed class BankConnectionRepository(IDbSession db) : RepositoryBase(db), IBankConnectionRepository
{
    private static readonly string Dto = $"""
        SELECT k.Id, k.BankAccountId, b.AccountCode AS BankAccountCode, b.BankName, b.AccountNo, k.ProviderCode, k.BaseUrl, k.ClientId,
               CAST(CASE WHEN k.SecretEncrypted IS NULL THEN 0 ELSE 1 END AS bit) AS HasSecret, k.SyncIntervalMinutes, k.LookbackDays, k.IsActive,
               k.LastSyncAt, k.LastSyncStatus, k.LastSyncMessage, {RowVersionB64("k.RowVersion")} AS RowVersion,
               CAST(CASE WHEN k.WebhookKeyHash IS NULL THEN 0 ELSE 1 END AS bit) AS HasWebhookKey, k.WebhookKeyHint, k.WebhookKeyCreatedAt, k.LastWebhookAt,
               k.WebhookAuth
        FROM pay.BankConnection k JOIN pay.BankAccount b ON b.Id = k.BankAccountId
        """;

    private const string Row = """
        SELECT Id, TenantId, CompanyId, BankAccountId, ProviderCode, BaseUrl, ClientId, SecretEncrypted, SyncIntervalMinutes, LookbackDays, IsActive, RowVersion
        FROM pay.BankConnection
        """;

    public async Task<IReadOnlyList<BankConnectionDto>> ListAsync(long tenantId, long companyId) =>
        (await QueryAsync<BankConnectionDto>($"{Dto} WHERE k.TenantId = @tenantId AND k.CompanyId = @companyId AND b.IsDeleted = 0 ORDER BY b.AccountCode",
            new { tenantId, companyId })).ToList();

    public Task<BankConnectionDto?> GetAsync(long tenantId, long id) =>
        FirstAsync<BankConnectionDto?>($"{Dto} WHERE k.TenantId = @tenantId AND k.Id = @id", new { tenantId, id });

    public Task<BankConnectionRow?> RowAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<BankConnectionRow?>($"{Row} {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE TenantId = @tenantId AND Id = @id", new { tenantId, id });

    public Task<BankConnectionRow?> ByAccountAsync(long tenantId, long bankAccountId, bool forUpdate = false) =>
        FirstAsync<BankConnectionRow?>($"{Row} {(forUpdate ? "WITH (UPDLOCK, HOLDLOCK)" : "")} WHERE TenantId = @tenantId AND BankAccountId = @bankAccountId",
            new { tenantId, bankAccountId });

    public Task<long> InsertAsync(long tenantId, long companyId, BankConnectionInput i, string providerCode, string? secretEncrypted, int lookbackDays, long userId) =>
        ScalarAsync<long>("""
            INSERT pay.BankConnection(TenantId, CompanyId, BankAccountId, ProviderCode, BaseUrl, ClientId, SecretEncrypted, SyncIntervalMinutes, LookbackDays,
                                      IsActive, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @BankAccountId, @providerCode, @BaseUrl, @ClientId, @secretEncrypted, @SyncIntervalMinutes, @lookbackDays,
                    @IsActive, NULLIF(@userId, 0))
            """, new { tenantId, companyId, i.BankAccountId, providerCode, i.BaseUrl, i.ClientId, secretEncrypted, i.SyncIntervalMinutes, lookbackDays, i.IsActive, userId });

    public async Task<bool> UpdateAsync(long id, BankConnectionInput i, string providerCode, string? secretEncrypted, int lookbackDays, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE pay.BankConnection
            SET ProviderCode = @providerCode, BaseUrl = @BaseUrl, ClientId = @ClientId, SecretEncrypted = COALESCE(@secretEncrypted, SecretEncrypted),
                SyncIntervalMinutes = @SyncIntervalMinutes, LookbackDays = @lookbackDays, IsActive = @IsActive, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = NULLIF(@userId, 0)
            WHERE Id = @id AND RowVersion = @rowVersion
            """, new { id, providerCode, i.BaseUrl, i.ClientId, secretEncrypted, i.SyncIntervalMinutes, lookbackDays, i.IsActive, rowVersion, userId }) == 1;

    public async Task<IReadOnlyList<BankConnectionRunDto>> RunsAsync(long connectionId, int take) =>
        (await QueryAsync<BankConnectionRunDto>("""
            SELECT TOP (@take) r.Id, r.TriggerKind, r.StartedAt, r.FinishedAt, r.Status, r.FromDate, r.ToDate, r.LineCount, r.Duplicates, r.Matched,
                   r.StatementId, r.Message, u.FullName AS CreatedByName
            FROM pay.BankConnectionRun r LEFT JOIN core.AppUser u ON u.Id = r.CreatedBy
            WHERE r.ConnectionId = @connectionId ORDER BY r.Id DESC
            """, new { connectionId, take })).ToList();

    public Task<long> StartRunAsync(long tenantId, long connectionId, string trigger, DateTime startedAt, DateOnly from, DateOnly to, long userId) =>
        ScalarAsync<long>("""
            INSERT pay.BankConnectionRun(TenantId, ConnectionId, TriggerKind, StartedAt, Status, FromDate, ToDate, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @connectionId, @trigger, @startedAt, N'RUNNING', @from, @to, NULLIF(@userId, 0))
            """, new { tenantId, connectionId, trigger, startedAt, from, to, userId });

    public Task FinishRunAsync(long runId, DateTime finishedAt, string status, int lines, int duplicates, int matched, long? statementId, string? message) =>
        ExecAsync("""
            UPDATE pay.BankConnectionRun SET FinishedAt = @finishedAt, Status = @status, LineCount = @lines, Duplicates = @duplicates, Matched = @matched,
                   StatementId = @statementId, Message = @message
            WHERE Id = @runId
            """, new { runId, finishedAt, status, lines, duplicates, matched, statementId, message });

    public Task SetLastSyncAsync(long id, DateTime at, string status, string? message) =>
        ExecAsync("UPDATE pay.BankConnection SET LastSyncAt = @at, LastSyncStatus = @status, LastSyncMessage = @message WHERE Id = @id",
            new { id, at, status, message });

    public Task<DateOnly?> LastStatementDateAsync(long bankAccountId) =>
        ScalarAsync<DateOnly?>("SELECT MAX(ToDate) FROM pay.BankStatement WHERE BankAccountId = @bankAccountId", new { bankAccountId });

    public async Task<IReadOnlyList<DueBankConnection>> DueAsync(DateTime utcNow) =>
        (await QueryAsync<DueBankConnection>("""
            SELECT TOP 200 k.Id, k.TenantId, k.CompanyId
            FROM pay.BankConnection k JOIN pay.BankAccount b ON b.Id = k.BankAccountId
            WHERE k.IsActive = 1 AND k.SyncIntervalMinutes IS NOT NULL AND b.IsDeleted = 0 AND b.Status = N'ACTIVE'
              AND (k.LastSyncAt IS NULL OR DATEADD(minute, k.SyncIntervalMinutes, k.LastSyncAt) <= @utcNow)
            ORDER BY k.LastSyncAt
            """, new { utcNow })).ToList();

    public Task<WebhookConnection?> ByWebhookKeyAsync(byte[] keyHash) =>
        FirstAsync<WebhookConnection?>("""
            SELECT Id, TenantId, CompanyId, BankAccountId, ProviderCode, IsActive, WebhookAuth, WebhookSecretEncrypted
            FROM pay.BankConnection WHERE WebhookKeyHash = @keyHash
            """, new { keyHash });

    public Task SetWebhookKeyAsync(long id, byte[]? keyHash, string? hint, DateTime? createdAt, long userId, string? auth = null, string? secretEncrypted = null) =>
        ExecAsync("""
            UPDATE pay.BankConnection SET WebhookKeyHash = @keyHash, WebhookKeyHint = @hint, WebhookKeyCreatedAt = @createdAt,
                   WebhookAuth = CASE WHEN @keyHash IS NULL THEN NULL ELSE ISNULL(@auth, N'APIKEY') END,
                   WebhookSecretEncrypted = CASE WHEN @keyHash IS NULL THEN NULL ELSE @secretEncrypted END,
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = NULLIF(@userId, 0)
            WHERE Id = @id
            """, new { id, keyHash, hint, createdAt, userId, auth, secretEncrypted });

    public Task TouchWebhookAsync(long id, DateTime at) =>
        ExecAsync("UPDATE pay.BankConnection SET LastWebhookAt = @at WHERE Id = @id", new { id, at });

    public Task InsertWebhookEventAsync(BankWebhookEventNew e) =>
        ExecAsync("""
            INSERT pay.BankWebhookEvent(TenantId, ConnectionId, ReceivedAt, Status, ExternalId, TxnDate, Direction, Amount, Reference, StatementLineId, Matched,
                                        Message, RemoteIp)
            VALUES (@TenantId, @ConnectionId, @ReceivedAt, @Status, @ExternalId, @TxnDate, @Direction, @Amount, @Reference, @StatementLineId, @Matched,
                    @Message, @RemoteIp)
            """, e);

    public async Task<IReadOnlyList<BankWebhookEventDto>> WebhookEventsAsync(long connectionId, int take) =>
        (await QueryAsync<BankWebhookEventDto>("""
            SELECT TOP (@take) e.Id, e.ReceivedAt, e.Status, e.ExternalId, e.TxnDate, e.Direction, e.Amount, e.Reference, e.StatementLineId,
                   l.StatementId, e.Matched, e.Message
            FROM pay.BankWebhookEvent e LEFT JOIN pay.BankStatementLine l ON l.Id = e.StatementLineId
            WHERE e.ConnectionId = @connectionId ORDER BY e.Id DESC
            """, new { connectionId, take })).ToList();
}
