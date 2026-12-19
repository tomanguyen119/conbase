using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Conbase.Application.Notifications;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Jobs;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Conbase.Infrastructure.Services;

/// <summary>
/// Web Push with the .NET crypto primitives only (no third-party library): RFC 8291 message encryption ("aes128gcm", RFC 8188 single record)
/// and RFC 8292 VAPID (ES256 JWT). Keys never leave this class in logs or errors.
/// </summary>
public static class WebPushCrypto
{
    public const int RecordSize = 4096;
    /// <summary>Largest plaintext that fits one record (and the 4 KB limit of the push services).</summary>
    public const int MaxPlaintext = 3800;

    /// <summary>New VAPID key pair (base64url): public = uncompressed point (65 bytes), private = scalar (32 bytes).</summary>
    public static (string PublicKey, string PrivateKey) GenerateVapidKeys()
    {
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = ec.ExportParameters(true);
        return (WebPushRules.ToBase64Url(Uncompressed(p.Q)), WebPushRules.ToBase64Url(p.D!));
    }

    /// <summary>Loads and checks the configured VAPID key pair (the public key must belong to the private key).</summary>
    public static ECDsa LoadVapidKey(PushOptions options)
    {
        var pub = WebPushRules.FromBase64Url(options.VapidPublicKey ?? "");
        var d = WebPushRules.FromBase64Url(options.VapidPrivateKey ?? "");
        if (pub.Length != 65 || pub[0] != 0x04 || d.Length != 32) throw new CryptographicException("Invalid VAPID key length.");
        var key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = d, Q = new ECPoint { X = pub[1..33], Y = pub[33..] } });
        var probe = RandomNumberGenerator.GetBytes(32);
        using var verifier = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = pub[1..33], Y = pub[33..] } });
        if (!verifier.VerifyData(probe, key.SignData(probe, HashAlgorithmName.SHA256), HashAlgorithmName.SHA256))
        {
            key.Dispose();
            throw new CryptographicException("VAPID public key does not match the private key.");
        }
        return key;
    }

    /// <summary>Authorization header value: "vapid t=&lt;ES256 JWT&gt;, k=&lt;public key&gt;" (audience = the push service origin, valid 12 h).</summary>
    public static string VapidAuthorization(Uri endpoint, ECDsa key, string publicKey, string subject, DateTimeOffset now)
    {
        static string B64(object o) => WebPushRules.ToBase64Url(JsonSerializer.SerializeToUtf8Bytes(o));
        var header = B64(new { typ = "JWT", alg = "ES256" });
        var claims = B64(new { aud = $"{endpoint.Scheme}://{endpoint.Authority}", exp = now.AddHours(12).ToUnixTimeSeconds(), sub = subject });
        var signingInput = $"{header}.{claims}";
        var signature = key.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"vapid t={signingInput}.{WebPushRules.ToBase64Url(signature)}, k={publicKey}";
    }

    /// <summary>
    /// RFC 8291 encryption for one browser: ECDH with a fresh key pair, HKDF with the browser's auth secret, AES-128-GCM, one record with the
    /// last-record delimiter. Returns header (salt | rs | idlen | sender public key) + ciphertext. <paramref name="sender"/> / <paramref name="salt"/>
    /// are for tests only.
    /// </summary>
    public static byte[] Encrypt(byte[] uaPublic, byte[] authSecret, byte[] plaintext, ECDiffieHellman? sender = null, byte[]? salt = null)
    {
        if (plaintext.Length > MaxPlaintext) throw new ArgumentException("Push payload too large.", nameof(plaintext));
        if (uaPublic.Length != 65 || uaPublic[0] != 0x04 || authSecret.Length != 16) throw new ArgumentException("Invalid subscription keys.");
        var own = sender is null;
        var as_ = sender ?? ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        try
        {
            var asPublic = Uncompressed(as_.ExportParameters(false).Q);
            using var ua = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = uaPublic[1..33], Y = uaPublic[33..] } });
            var ecdhSecret = as_.DeriveRawSecretAgreement(ua.PublicKey);
            salt ??= RandomNumberGenerator.GetBytes(16);
            var (cek, nonce) = DeriveKeys(ecdhSecret, authSecret, uaPublic, asPublic, salt);

            var plain = new byte[plaintext.Length + 1];
            plaintext.CopyTo(plain, 0);
            plain[^1] = 0x02; // last record, no padding
            var cipher = new byte[plain.Length];
            var tag = new byte[16];
            using (var gcm = new AesGcm(cek, 16)) gcm.Encrypt(nonce, plain, cipher, tag);

            var output = new byte[16 + 4 + 1 + 65 + cipher.Length + 16];
            salt.CopyTo(output, 0);
            output[16] = (RecordSize >> 24) & 0xFF; output[17] = (RecordSize >> 16) & 0xFF; output[18] = (RecordSize >> 8) & 0xFF; output[19] = RecordSize & 0xFF;
            output[20] = 65;
            asPublic.CopyTo(output, 21);
            cipher.CopyTo(output, 86);
            tag.CopyTo(output, 86 + cipher.Length);
            return output;
        }
        finally { if (own) as_.Dispose(); }
    }

    /// <summary>RFC 8291 §3.3–3.4 key schedule (shared by encryption and the test decryption).</summary>
    public static (byte[] Cek, byte[] Nonce) DeriveKeys(byte[] ecdhSecret, byte[] authSecret, byte[] uaPublic, byte[] asPublic, byte[] salt)
    {
        var keyInfo = Concat(Encoding.ASCII.GetBytes("WebPush: info\0"), uaPublic, asPublic);
        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, ecdhSecret, 32, authSecret, keyInfo);
        var prk = HKDF.Extract(HashAlgorithmName.SHA256, ikm, salt);
        var cek = HKDF.Expand(HashAlgorithmName.SHA256, prk, 16, Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0"));
        var nonce = HKDF.Expand(HashAlgorithmName.SHA256, prk, 12, Encoding.ASCII.GetBytes("Content-Encoding: nonce\0"));
        return (cek, nonce);
    }

    public static byte[] Uncompressed(ECPoint q) => Concat([0x04], q.X!, q.Y!);

    private static byte[] Concat(params byte[][] parts)
    {
        var r = new byte[parts.Sum(p => p.Length)];
        var o = 0;
        foreach (var p in parts) { p.CopyTo(r, o); o += p.Length; }
        return r;
    }
}

/// <summary>
/// Sends queued Web Push messages (core.OutboxMessage channel PUSH, V095) to every active device of the recipient. A message is SENT once at
/// least one device accepted it. A device the push service reports gone (404 / 410) is revoked; one that keeps failing is revoked after 5
/// failures. Errors record only HTTP status codes – never the endpoint, keys or payload.
/// </summary>
public sealed class PushDispatcher(DatabaseOptions db, PushOptions push, JobOptions job, IHttpClientFactory httpFactory, ILogger<PushDispatcher> logger)
    : BackgroundService
{
    public const string HttpClientName = "webpush";
    private const int MaxAttempts = 5, MaxDeviceFailures = 5;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!job.Enabled) return;
        if (!push.Enabled)
        {
            logger.LogInformation("Push:VapidPublicKey / VapidPrivateKey / Subject are not configured – Web Push is off (push messages stay queued).");
            return;
        }
        ECDsa key;
        try { key = WebPushCrypto.LoadVapidKey(push); }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            logger.LogWarning("Push VAPID keys are invalid – Web Push is off. Generate a pair with: dotnet Conbase.Api.dll --generate-vapid-keys");
            return;
        }
        using (key)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try { await DispatchBatchAsync(key, stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
                catch (Exception ex) { logger.LogError(ex, "Push dispatch failed"); }
                if (!await JobOptions.DelayAsync(TimeSpan.FromSeconds(job.IntervalSeconds), stoppingToken)) return;
            }
        }
    }

    public async Task<int> DispatchBatchAsync(ECDsa key, CancellationToken ct)
    {
        await using var conn = new SqlConnection(db.ConnectionString);
        await conn.OpenAsync(ct);
        // claim a batch (lease 5 minutes) so two API instances never send the same message
        var batch = (await conn.QueryAsync<(long Id, long TenantId, string Recipient, string Body, int Attempts)>("""
            UPDATE TOP (50) core.OutboxMessage SET NextAttemptAt = DATEADD(MINUTE, 5, sysutcdatetime())
            OUTPUT inserted.Id, inserted.TenantId, inserted.Recipient, inserted.Body, inserted.Attempts
            WHERE Status = N'PENDING' AND Channel = N'PUSH' AND (NextAttemptAt IS NULL OR NextAttemptAt <= sysutcdatetime())
            """)).ToList();
        var http = httpFactory.CreateClient(HttpClientName);
        foreach (var m in batch)
        {
            var attempts = m.Attempts + 1;
            if (!long.TryParse(m.Recipient, out var userId))
            {
                await FinishAsync(conn, m.Id, attempts, "FAILED", "Người nhận không hợp lệ.", null);
                continue;
            }
            var devices = (await conn.QueryAsync<PushSubscriptionRow>("""
                SELECT Id, TenantId, UserId, Endpoint, P256dh, Auth, FailCount FROM core.PushSubscription
                WHERE TenantId = @TenantId AND UserId = @userId AND RevokedAt IS NULL
                """, new { m.TenantId, userId })).ToList();
            if (devices.Count == 0)
            {
                await FinishAsync(conn, m.Id, attempts, "FAILED", "Người nhận không còn thiết bị đăng ký.", null);
                continue;
            }
            var payload = Encoding.UTF8.GetBytes(m.Body);
            var ok = false; var retry = false;
            var codes = new List<string>();
            foreach (var d in devices)
            {
                var outcome = await SendOneAsync(http, key, d, payload, ct);
                codes.Add(outcome.Code);
                switch (outcome.Kind)
                {
                    case SendKind.Ok:
                        ok = true;
                        await conn.ExecuteAsync("UPDATE core.PushSubscription SET LastSuccessAt = sysutcdatetime(), FailCount = 0 WHERE Id = @Id", new { d.Id });
                        break;
                    case SendKind.Gone:
                        await Revoke(conn, d.Id, "EXPIRED");
                        break;
                    case SendKind.Retry:
                        retry = true;
                        await conn.ExecuteAsync("UPDATE core.PushSubscription SET FailCount = FailCount + 1 WHERE Id = @Id", new { d.Id });
                        break;
                    default:
                        if (d.FailCount + 1 >= MaxDeviceFailures) await Revoke(conn, d.Id, "FAILED");
                        else await conn.ExecuteAsync("UPDATE core.PushSubscription SET FailCount = FailCount + 1 WHERE Id = @Id", new { d.Id });
                        break;
                }
            }
            var error = string.Join(", ", codes);
            if (ok) await FinishAsync(conn, m.Id, attempts, "SENT", null, null);
            else if (retry && attempts < MaxAttempts) await FinishAsync(conn, m.Id, attempts, "PENDING", error, TimeSpan.FromMinutes(Math.Pow(2, attempts)));
            else await FinishAsync(conn, m.Id, attempts, "FAILED", error, null);
        }
        return batch.Count;
    }

    private enum SendKind { Ok, Gone, Retry, Failed }

    private async Task<(SendKind Kind, string Code)> SendOneAsync(HttpClient http, ECDsa key, PushSubscriptionRow d, byte[] payload, CancellationToken ct)
    {
        if (!Uri.TryCreate(d.Endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !push.HostAllowed(uri.Host))
            return (SendKind.Gone, "host"); // configuration narrowed since registration: the device is revoked
        try
        {
            var body = WebPushCrypto.Encrypt(WebPushRules.FromBase64Url(d.P256dh), WebPushRules.FromBase64Url(d.Auth), payload);
            using var req = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new ByteArrayContent(body) };
            req.Content.Headers.ContentType = new("application/octet-stream");
            req.Content.Headers.ContentEncoding.Add("aes128gcm");
            req.Headers.TryAddWithoutValidation("TTL", "86400");
            req.Headers.TryAddWithoutValidation("Urgency", "normal");
            req.Headers.TryAddWithoutValidation("Authorization", WebPushCrypto.VapidAuthorization(uri, key, push.VapidPublicKey!, push.Subject!, DateTimeOffset.UtcNow));
            using var res = await http.SendAsync(req, ct);
            var code = ((int)res.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return res.StatusCode switch
            {
                _ when res.IsSuccessStatusCode => (SendKind.Ok, code),
                HttpStatusCode.NotFound or HttpStatusCode.Gone => (SendKind.Gone, code),
                HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout => (SendKind.Retry, code),
                _ when (int)res.StatusCode >= 500 => (SendKind.Retry, code),
                _ => (SendKind.Failed, code),
            };
        }
        catch (HttpRequestException) { return (SendKind.Retry, "network"); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return (SendKind.Retry, "timeout"); }
        catch (Exception ex) when (ex is ArgumentException or FormatException or CryptographicException or PlatformNotSupportedException) { return (SendKind.Failed, "keys"); } // invalid key: PlatformNotSupportedException on Windows CNG
    }

    private static Task Revoke(SqlConnection conn, long id, string reason) =>
        conn.ExecuteAsync("UPDATE core.PushSubscription SET RevokedAt = sysutcdatetime(), RevokeReason = @reason, FailCount = FailCount + 1 WHERE Id = @id AND RevokedAt IS NULL",
            new { id, reason });

    private static Task FinishAsync(SqlConnection conn, long id, int attempts, string status, string? error, TimeSpan? retryIn) =>
        conn.ExecuteAsync("""
            UPDATE core.OutboxMessage SET Status = @status, Attempts = @attempts, LastError = LEFT(@error, 2000),
                SentAt = CASE WHEN @status = N'SENT' THEN sysutcdatetime() ELSE SentAt END,
                NextAttemptAt = CASE WHEN @retrySeconds IS NULL THEN NULL ELSE DATEADD(SECOND, @retrySeconds, sysutcdatetime()) END
            WHERE Id = @id
            """, new { id, attempts, status, error, retrySeconds = retryIn is { } r ? (int?)r.TotalSeconds : null });
}
