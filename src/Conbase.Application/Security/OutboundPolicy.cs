using System.Net;
using System.Net.Sockets;
using Conbase.Shared;

namespace Conbase.Application.Security;

/// <summary>
/// Server-side outbound policy for URLs that tenant administrators may configure (AI provider, HrOnline).
/// AllowPrivateNetworks is for on-premise installs whose LLM / HR system lives on the LAN; it is off by default (cloud).
/// Bound from configuration section Security:Outbound – set by the operator, never by a tenant.
/// </summary>
public sealed class OutboundOptions
{
    public bool AllowPrivateNetworks { get; set; }
    /// <summary>Hosts always allowed (exact, case-insensitive), e.g. an internal gateway.</summary>
    public string[] AllowedHosts { get; set; } = [];
    public long MaxResponseBytes { get; set; } = 16 * 1024 * 1024;

    public bool HostAllowed(string host) => AllowPrivateNetworks || AllowedHosts.Any(h => string.Equals(h, host, StringComparison.OrdinalIgnoreCase));
}

public static class OutboundPolicy
{
    /// <summary>Loopback, private, link-local (cloud metadata 169.254.169.254), CGNAT, ULA, multicast and reserved space.</summary>
    public static bool IsBlocked(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.None)) return true;
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            return b[0] == 10 || b[0] == 0 || b[0] == 127
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)   // CGNAT
                || (b[0] == 192 && b[1] == 0 && b[2] == 0)      // IETF protocol assignments
                || (b[0] == 198 && (b[1] == 18 || b[1] == 19))  // benchmarking
                || b[0] >= 224;                                 // multicast, reserved, broadcast
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast
                || (b[0] & 0xFE) == 0xFC                        // fc00::/7 unique local
                || (b[0] == 0x20 && b[1] == 0x02)               // 6to4 can embed private v4
                || (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B); // NAT64
        }
        return true;
    }

    /// <summary>Save-time check (scheme, credentials, literal internal addresses and names). The connect-time check after DNS is the real guard.</summary>
    public static string? Reject(Uri uri, OutboundOptions o)
    {
        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment))
            return "Địa chỉ không được chứa tham số, phân đoạn hay thông tin đăng nhập.";
        var allowed = o.HostAllowed(uri.Host);
        if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && allowed))
            return "Địa chỉ phải dùng https.";
        if (allowed) return null;
        var host = uri.Host.TrimEnd('.');
        if (uri.IsLoopback || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || !host.Contains('.') && !IPAddress.TryParse(host.Trim('[', ']'), out _))
            return "Không cho phép địa chỉ máy chủ nội bộ.";
        if (IPAddress.TryParse(host.Trim('[', ']'), out var ip) && IsBlocked(ip)) return "Không cho phép địa chỉ IP nội bộ hoặc dành riêng.";
        return null;
    }

    /// <summary>Validates and normalises a configured base URL (trailing slash removed); throws a field validation error.</summary>
    public static string ValidateBaseUrl(string url, string field, OutboundOptions o)
    {
        url = url.Trim().TrimEnd('/');
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            throw ValidationException.For(field, "Địa chỉ phải là URL https hợp lệ.");
        if (Reject(uri, o) is { } reason) throw ValidationException.For(field, reason);
        return url;
    }

    /// <summary>The host a stored credential is bound to; a key must be re-entered when this changes, so it is never sent to a new server.</summary>
    public static string CredentialAudience(string? baseUrl, string fallback) =>
        baseUrl is not null && Uri.TryCreate(baseUrl, UriKind.Absolute, out var u) ? $"{u.Scheme}://{u.Authority}".ToLowerInvariant() : fallback;
}
