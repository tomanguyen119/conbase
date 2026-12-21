using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Conbase.Application.Abstractions;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Services;

public sealed class SystemClock : IClock
{
    private static readonly TimeZoneInfo Vn = FindZone();
    public DateTime UtcNow => DateTime.UtcNow;
    /// <summary>Business date in the company's local time zone (Asia/Ho_Chi_Minh).</summary>
    public DateOnly Today => BusinessDate(DateTime.UtcNow);
    /// <summary>The business date (Asia/Ho_Chi_Minh) of a UTC instant.</summary>
    public static DateOnly BusinessDate(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Vn));

    private static TimeZoneInfo FindZone()
    {
        foreach (var id in new[] { "Asia/Ho_Chi_Minh", "SE Asia Standard Time" })
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var tz)) return tz;
        return TimeZoneInfo.CreateCustomTimeZone("ICT", TimeSpan.FromHours(7), "ICT", "ICT");
    }
}

public sealed class AuditService(IDbSession db, ICurrentUser me) : RepositoryBase(db), IAuditService
{
    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
        MaxDepth = 16,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // stored in DB (never rendered as HTML) – keep Vietnamese readable
    };

    public Task WriteAsync(string action, string entityName, long? entityId, object? before, object? after, CancellationToken ct = default)
    {
        var beforeJson = before is null ? null : JsonSerializer.Serialize(before, Json);
        var afterJson = after is null ? null : JsonSerializer.Serialize(after, Json);
        return ExecAsync("""
            INSERT core.AuditLog(TenantId, CompanyId, ProjectId, UserId, Action, EntityName, EntityId, BeforeJson, AfterJson, IpAddress, CorrelationId)
            VALUES (@TenantId, @CompanyId, @ProjectId, @UserId, @Action, @EntityName, @EntityId, @Before, @After, @Ip, @Corr)
            """,
            new
            {
                me.TenantId,
                CompanyId = me.CompanyId == 0 ? (long?)null : me.CompanyId,
                ProjectId = ProjectOf(entityName, entityId, afterJson, beforeJson),
                UserId = me.UserId == 0 ? (long?)null : me.UserId,
                Action = action,
                EntityName = entityName,
                EntityId = entityId,
                Before = beforeJson,
                After = afterJson,
                Ip = me.IpAddress,
                Corr = me.CorrelationId,
            });
    }

    /// <summary>
    /// H-05 (V120): the project an audit row belongs to, so the audit log can follow project data scope – the project itself, or a top-level
    /// "ProjectId" in the data after (else before) the change. Null when unknown: the row is then company-level (CompanyId).
    /// </summary>
    public static long? ProjectOf(string entityName, long? entityId, string? afterJson, string? beforeJson)
    {
        if (entityName == "prj.Project") return entityId;
        return ProjectIdIn(afterJson) ?? ProjectIdIn(beforeJson);
    }

    private static long? ProjectIdIn(string? json)
    {
        if (json is null || !json.Contains("rojectId\"", StringComparison.Ordinal)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var p in doc.RootElement.EnumerateObject())
                if (p.Name.Equals("ProjectId", StringComparison.OrdinalIgnoreCase))
                    return p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt64(out var id) && id > 0 ? id : null;
            return null;
        }
        catch (JsonException) { return null; }
    }
}

/// <summary>Gap-free per company/year counters; UPDLOCK+HOLDLOCK serialises concurrent allocations within the caller's transaction.</summary>
public sealed class NumberingService(IDbSession db, ICurrentUser me, IClock clock) : RepositoryBase(db), INumberingService
{
    public Task<string> NextAsync(string sequenceCode, string prefix, CancellationToken ct = default) => NextForYearAsync(sequenceCode, prefix, clock.Today.Year);

    /// <summary>A B-04: the number of a document dated <paramref name="documentDate"/> is taken from the counter of that date's year.</summary>
    public Task<string> NextAsync(string sequenceCode, string prefix, DateOnly documentDate, CancellationToken ct = default) =>
        NextForYearAsync(sequenceCode, prefix, documentDate.Year);

    private async Task<string> NextForYearAsync(string sequenceCode, string prefix, int year)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("Numbering must run inside a transaction.");
        var period = year.ToString();
        var row = await FirstAsync<(long Value, short Padding, string Prefix)>("""
            MERGE core.NumberSequence WITH (UPDLOCK, HOLDLOCK, INDEX(UX_core_NumberSequence_1)) AS t
            USING (SELECT @CompanyId AS CompanyId, @Code AS SequenceCode, @Period AS PeriodKey) AS s
               ON t.CompanyId = s.CompanyId AND t.SequenceCode = s.SequenceCode AND t.PeriodKey = s.PeriodKey
            WHEN MATCHED THEN UPDATE SET CurrentValue = t.CurrentValue + 1, UpdatedAt = sysutcdatetime()
            WHEN NOT MATCHED THEN INSERT (TenantId, CompanyId, SequenceCode, PeriodKey, Prefix, Padding, CurrentValue)
                 VALUES (@TenantId, @CompanyId, @Code, @Period, @Prefix, 5, 1)
            OUTPUT inserted.CurrentValue, inserted.Padding, inserted.Prefix;
            """, new { me.TenantId, me.CompanyId, Code = sequenceCode, Period = period, Prefix = prefix });
        return $"{row.Prefix}-{period}-{row.Value.ToString().PadLeft(row.Padding, '0')}";
    }

    public async Task EnsureAtLeastAsync(string sequenceCode, string prefix, long value, CancellationToken ct = default)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("Numbering must run inside a transaction.");
        await ExecAsync("""
            MERGE core.NumberSequence WITH (UPDLOCK, HOLDLOCK, INDEX(UX_core_NumberSequence_1)) AS t
            USING (SELECT @CompanyId AS CompanyId, @Code AS SequenceCode, @Period AS PeriodKey) AS s
               ON t.CompanyId = s.CompanyId AND t.SequenceCode = s.SequenceCode AND t.PeriodKey = s.PeriodKey
            WHEN MATCHED AND t.CurrentValue < @Value THEN UPDATE SET CurrentValue = @Value, UpdatedAt = sysutcdatetime()
            WHEN NOT MATCHED THEN INSERT (TenantId, CompanyId, SequenceCode, PeriodKey, Prefix, Padding, CurrentValue)
                 VALUES (@TenantId, @CompanyId, @Code, @Period, @Prefix, 5, @Value);
            """, new { me.TenantId, me.CompanyId, Code = sequenceCode, Period = clock.Today.Year.ToString(), Prefix = prefix, Value = value });
    }
}

public sealed class NotificationService(IDbSession db) : RepositoryBase(db), INotificationService
{
    public async Task NotifyAsync(long tenantId, IEnumerable<long> userIds, string category, string title, string? body, string? entityName, long? entityId, CancellationToken ct = default)
    {
        foreach (var uid in userIds.Distinct())
            await ExecAsync("""
                INSERT core.Notification(TenantId, UserId, Category, Title, Body, EntityName, EntityId)
                VALUES (@tenantId, @uid, @category, @title, @body, @entityName, @entityId)
                """, new { tenantId, uid, category, title = Trunc(title, 255), body = Trunc(body, 2000), entityName, entityId });
    }

    public async Task<int> NotifyOnceAsync(long tenantId, IEnumerable<long> userIds, string dedupKey, string category, string title, string? body,
        string? entityName, long? entityId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(dedupKey) || dedupKey.Length > 200) throw new ArgumentException("dedupKey must be 1–200 characters.", nameof(dedupKey));
        var created = 0;
        foreach (var uid in userIds.Distinct())
        {
            try
            {
                created += await ExecAsync("""
                    INSERT core.Notification(TenantId, UserId, Category, Title, Body, EntityName, EntityId, DedupKey)
                    SELECT @tenantId, @uid, @category, @title, @body, @entityName, @entityId, @dedupKey
                    WHERE NOT EXISTS (SELECT 1 FROM core.Notification WITH (UPDLOCK, HOLDLOCK)
                                      WHERE TenantId = @tenantId AND UserId = @uid AND DedupKey = @dedupKey)
                    """, new { tenantId, uid, category, title = Trunc(title, 255), body = Trunc(body, 2000), entityName, entityId, dedupKey });
            }
            catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 2601 or 2627)
            {
                // a concurrent sender with the same key won: the user already has this notification
            }
        }
        return created;
    }

    public async Task PushAsync(long tenantId, IEnumerable<long> userIds, string title, string? body, string url, CancellationToken ct = default)
    {
        if (!url.StartsWith('/') || url.StartsWith("//")) throw new ArgumentException("url must be an in-app path.", nameof(url));
        var payload = System.Text.Json.JsonSerializer.Serialize(new { title = Trunc(title, 200), body = Trunc(body, 500), url });
        foreach (var uid in userIds.Distinct())
            await ExecAsync("""
                INSERT core.OutboxMessage(TenantId, Channel, Recipient, Subject, Body)
                SELECT @tenantId, N'PUSH', CONVERT(nvarchar(20), @uid), @title, @payload
                WHERE EXISTS (SELECT 1 FROM core.PushSubscription WHERE TenantId = @tenantId AND UserId = @uid AND RevokedAt IS NULL)
                """, new { tenantId, uid, title = Trunc(title, 255), payload });
    }

    public async Task EmailAsync(long tenantId, IEnumerable<long> userIds, string subject, string body, bool onlyIfOptedIn, CancellationToken ct = default)
    {
        foreach (var uid in userIds.Distinct())
        {
            var optInCheck = onlyIfOptedIn;
            if (onlyIfOptedIn && SqlCompat.Legacy)
            {
                // SQL Server 2014 (no JSON_VALUE): the preference is read here
                if (!EmailApprovalOptedIn(await ScalarAsync<string?>(
                        "SELECT TOP 1 PrefValue FROM core.UserPreference WHERE TenantId = @tenantId AND UserId = @uid AND PrefKey = N'notify.channels'",
                        new { tenantId, uid }))) continue;
                optInCheck = false;
            }
            // SQL Server 2014 compiles the whole statement: JSON_VALUE must not appear in it at all, even behind @onlyIfOptedIn = 0
            const string insert = """
                INSERT core.OutboxMessage(TenantId, Channel, Recipient, Subject, Body)
                SELECT u.TenantId, N'EMAIL', u.Email, @subject, @body FROM core.AppUser u
                WHERE u.TenantId = @tenantId AND u.Id = @uid AND u.IsDeleted = 0 AND u.Status = N'ACTIVE' AND LEN(u.Email) > 3
                """;
            const string optedIn = """
                  AND EXISTS (SELECT 1 FROM core.UserPreference p WHERE p.TenantId = u.TenantId AND p.UserId = u.Id
                       AND p.PrefKey = N'notify.channels' AND JSON_VALUE(p.PrefValue, '$.emailApproval') = 'true')
                """;
            await ExecAsync(optInCheck ? insert + optedIn : insert, new { tenantId, uid, subject = Trunc(subject, 255), body = Trunc(body, 8000) });
        }
    }

    /// <summary>The JSON_VALUE(PrefValue, '$.emailApproval') = 'true' test: a JSON true or the string "true".</summary>
    private static bool EmailApprovalOptedIn(string? prefValue)
    {
        if (string.IsNullOrWhiteSpace(prefValue)) return false;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(prefValue);
            return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object && doc.RootElement.TryGetProperty("emailApproval", out var v)
                && (v.ValueKind == System.Text.Json.JsonValueKind.True || (v.ValueKind == System.Text.Json.JsonValueKind.String && v.GetString() == "true"));
        }
        catch (System.Text.Json.JsonException) { return false; }
    }

    private static string? Trunc(string? s, int n) => s is null || s.Length <= n ? s : s[..n];
}

public sealed class FileStorageOptions
{
    public string RootPath { get; set; } = "storage";
}

/// <summary>Local/NAS file store (On-Premise). Keys are server-generated – user file names never reach the file system.</summary>
public sealed class LocalFileStorage(FileStorageOptions options) : IFileStorage
{
    public async Task<StoredFile> SaveAsync(long tenantId, Stream content, string extension, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var key = $"{tenantId}/{now:yyyy}/{now:MM}/{Guid.NewGuid():N}{extension}";
        var full = Resolve(key);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long size = 0;
        await using (var fs = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            var buffer = new byte[81920];
            int read;
            while ((read = await content.ReadAsync(buffer, ct)) > 0)
            {
                sha.AppendData(buffer, 0, read);
                await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                size += read;
            }
        }
        return new StoredFile(key, size, Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant());
    }

    public Task<Stream> OpenReadAsync(string storageKey, CancellationToken ct) =>
        Task.FromResult<Stream>(new FileStream(Resolve(storageKey), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true));

    private string Resolve(string key)
    {
        var root = Path.GetFullPath(options.RootPath);
        var full = Path.GetFullPath(Path.Combine(root, key));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new InvalidOperationException("Invalid storage key.");
        return full;
    }
}
