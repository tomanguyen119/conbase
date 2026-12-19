using System.Security.Cryptography;
using System.Text;
using Conbase.Application.Abstractions;
using Conbase.Shared;

namespace Conbase.Application.Notifications;

/// <summary>
/// Web Push (V095; RFC 8030 delivery, RFC 8291 message encryption, RFC 8292 VAPID). Push is off unless all three VAPID settings are configured.
/// The private key is read from configuration only (environment / secret store), never stored in the database and never logged.
/// </summary>
public sealed class PushOptions
{
    /// <summary>Uncompressed P-256 public key (65 bytes), base64url – handed to browsers as applicationServerKey.</summary>
    public string? VapidPublicKey { get; set; }
    /// <summary>P-256 private scalar (32 bytes), base64url. Secret.</summary>
    public string? VapidPrivateKey { get; set; }
    /// <summary>Contact for the push services: "mailto:…" or an https URL (RFC 8292 "sub").</summary>
    public string? Subject { get; set; }
    /// <summary>Push service hosts a subscription may point to ("host" exact, ".suffix" for subdomains). SSRF guard: anything else is refused.</summary>
    public List<string> AllowedHosts { get; set; } =
        ["fcm.googleapis.com", "updates.push.services.mozilla.com", ".push.services.mozilla.com", ".notify.windows.com", "web.push.apple.com"];
    /// <summary>Active devices per user; registering more revokes the oldest.</summary>
    public int MaxDevicesPerUser { get; set; } = 10;

    public bool Enabled => !string.IsNullOrWhiteSpace(VapidPublicKey) && !string.IsNullOrWhiteSpace(VapidPrivateKey) && !string.IsNullOrWhiteSpace(Subject);

    public bool HostAllowed(string host)
    {
        host = host.ToLowerInvariant();
        return AllowedHosts.Any(a => a.StartsWith('.') ? host.EndsWith(a.ToLowerInvariant(), StringComparison.Ordinal) && host.Length > a.Length
                                                        : host == a.ToLowerInvariant());
    }
}

public sealed record PushConfigDto(bool Enabled, string? PublicKey);
public sealed record PushSubscribeInput(string? Endpoint, string? P256dh, string? Auth, string? UserAgent);
public sealed record PushUnsubscribeInput(string? Endpoint);
public sealed record PushDeviceDto(long Id, string Host, string? UserAgent, DateTime CreatedAt, DateTime? LastSuccessAt, bool ThisDevice);

public sealed record PushSubscriptionRow(long Id, long TenantId, long UserId, string Endpoint, string P256dh, string Auth, int FailCount);

public interface IPushSubscriptionRepository
{
    /// <summary>Insert or take over (same browser endpoint, any user / tenant) and reactivate. Returns the row id.</summary>
    Task<long> UpsertAsync(long tenantId, long userId, string endpoint, byte[] endpointHash, string p256dh, string auth, string? userAgent);
    Task<int> RevokeOldestBeyondAsync(long tenantId, long userId, int keep);
    Task<long?> RevokeOwnAsync(long tenantId, long userId, byte[] endpointHash, string reason);
    Task<int> RevokeOwnByIdAsync(long tenantId, long userId, long id);
    Task<IReadOnlyList<(long Id, string Endpoint, string? UserAgent, DateTime CreatedAt, DateTime? LastSuccessAt)>> ListOwnAsync(long tenantId, long userId);
}

public static class WebPushRules
{
    public const int MaxEndpoint = 1000;

    public static byte[] EndpointHash(string endpoint) => SHA256.HashData(Encoding.UTF8.GetBytes(endpoint));

    public static byte[] FromBase64Url(string s)
    {
        var b = s.Replace('-', '+').Replace('_', '/');
        b = b.PadRight(b.Length + (4 - b.Length % 4) % 4, '=');
        return Convert.FromBase64String(b);
    }

    public static string ToBase64Url(ReadOnlySpan<byte> bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Validates a browser subscription: https endpoint on an allowed push service, P-256 public key (65 bytes, uncompressed), 16-byte auth secret.</summary>
    public static (Uri Endpoint, string P256dh, string Auth) Validate(PushSubscribeInput? input, PushOptions options)
    {
        var endpoint = input?.Endpoint?.Trim();
        if (string.IsNullOrEmpty(endpoint) || endpoint.Length > MaxEndpoint || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort)
            throw ValidationException.For("endpoint", "Địa chỉ nhận thông báo đẩy không hợp lệ.");
        if (!options.HostAllowed(uri.Host)) throw ValidationException.For("endpoint", "Dịch vụ thông báo đẩy của trình duyệt này chưa được hỗ trợ.");
        byte[] key, auth;
        try
        {
            key = FromBase64Url(input!.P256dh ?? "");
            auth = FromBase64Url(input.Auth ?? "");
        }
        catch (FormatException) { throw ValidationException.For("keys", "Khóa đăng ký thông báo đẩy không hợp lệ."); }
        if (key.Length != 65 || key[0] != 0x04 || auth.Length != 16) throw ValidationException.For("keys", "Khóa đăng ký thông báo đẩy không hợp lệ.");
        try
        {
            using var ec = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = key[1..33], Y = key[33..] } });
        }
        // not a point on P-256: CryptographicException on Linux, PlatformNotSupportedException (wrapping it) on Windows CNG
        catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException) { throw ValidationException.For("keys", "Khóa đăng ký thông báo đẩy không hợp lệ."); }
        return (uri, ToBase64Url(key), ToBase64Url(auth));
    }
}

/// <summary>
/// The caller's own devices for Web Push. Tenant and user always come from the token. Registering is the user's choice per browser; the endpoint
/// and keys are the browser's public subscription data. Audit records only the push service host (the endpoint path identifies the device).
/// </summary>
public sealed class PushSubscriptionService(IPushSubscriptionRepository repo, ICurrentUser me, PushOptions options, IAuditService audit, IDbSession db)
{
    public PushConfigDto Config() => new(options.Enabled, options.Enabled ? options.VapidPublicKey : null);

    public async Task<IReadOnlyList<PushDeviceDto>> ListAsync(string? currentEndpoint)
    {
        var current = Uri.TryCreate(currentEndpoint?.Trim(), UriKind.Absolute, out var cu) ? cu.AbsoluteUri : null;
        var rows = await repo.ListOwnAsync(me.TenantId, me.UserId);
        return rows.Select(r => new PushDeviceDto(r.Id, new Uri(r.Endpoint).Host, r.UserAgent, r.CreatedAt, r.LastSuccessAt,
            current is not null && r.Endpoint == current)).ToList();
    }

    public async Task<long> SubscribeAsync(PushSubscribeInput input)
    {
        if (!options.Enabled) throw new BusinessRuleException("PUSH_DISABLED", "Máy chủ chưa bật thông báo đẩy.");
        var (uri, key, auth) = WebPushRules.Validate(input, options);
        var ua = string.IsNullOrWhiteSpace(input.UserAgent) ? null : input.UserAgent.Trim();
        if (ua is { Length: > 300 }) ua = ua[..300];
        var endpoint = uri.AbsoluteUri;
        return await db.InTransactionAsync(async () =>
        {
            var id = await repo.UpsertAsync(me.TenantId, me.UserId, endpoint, WebPushRules.EndpointHash(endpoint), key, auth, ua);
            await repo.RevokeOldestBeyondAsync(me.TenantId, me.UserId, Math.Max(1, options.MaxDevicesPerUser));
            await audit.WriteAsync("PUSH_SUBSCRIBE", "core.PushSubscription", id, null, new { host = uri.Host });
            return id;
        });
    }

    public async Task<bool> UnsubscribeAsync(PushUnsubscribeInput input)
    {
        var endpoint = input?.Endpoint?.Trim();
        if (string.IsNullOrEmpty(endpoint) || endpoint.Length > WebPushRules.MaxEndpoint || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
            throw ValidationException.For("endpoint", "Địa chỉ nhận thông báo đẩy không hợp lệ.");
        var id = await repo.RevokeOwnAsync(me.TenantId, me.UserId, WebPushRules.EndpointHash(uri.AbsoluteUri), "USER");
        if (id is null) return false;
        await audit.WriteAsync("PUSH_UNSUBSCRIBE", "core.PushSubscription", id, null, new { host = uri.Host });
        return true;
    }

    public async Task<bool> RevokeAsync(long id)
    {
        if (await repo.RevokeOwnByIdAsync(me.TenantId, me.UserId, id) == 0) throw new NotFoundException("Thiết bị", id);
        await audit.WriteAsync("PUSH_UNSUBSCRIBE", "core.PushSubscription", id, null, null);
        return true;
    }
}
