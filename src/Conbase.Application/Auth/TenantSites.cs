using Conbase.Shared;

namespace Conbase.Application.Auth;

/// <summary>Operator settings (section Tenancy).</summary>
public sealed class TenancyOptions
{
    /// <summary>
    /// Tenant used when the request's host is not mapped in core.TenantHost (single-enterprise servers, development). Empty = none: an unmapped link
    /// then has no enterprise and the sign-in screens say so.
    /// </summary>
    public string? DefaultTenantCode { get; set; }
}

/// <summary>The enterprise a link belongs to.</summary>
public sealed record TenantSite(long TenantId, string TenantCode, string TenantName, string Status);

/// <summary>What the sign-in screens show for the current link: whether it belongs to an (active) enterprise, and its name.</summary>
public sealed record TenantSiteDto(bool Resolved, string? TenantName);

public interface ITenantSiteRepository
{
    Task<TenantSite?> ByHostAsync(string hostName);
    Task<TenantSite?> ByCodeAsync(string tenantCode);
}

/// <summary>
/// Each enterprise signs in on its own link (V083): the tenant is decided by the request's host name (core.TenantHost), never typed by the user.
/// Fallback <see cref="TenancyOptions.DefaultTenantCode"/> for servers of a single enterprise. When neither applies, an enterprise code sent by an
/// older client is still honoured (legacy API clients); when the link has an enterprise, a different code sent by the client is refused.
/// The host only chooses where the credentials are checked – it grants nothing by itself.
/// </summary>
public sealed class TenantSiteResolver(ITenantSiteRepository repo, TenancyOptions options)
{
    public const string WrongLink = "Đường dẫn này thuộc doanh nghiệp khác. Hãy mở đúng đường link đăng nhập của doanh nghiệp bạn.";
    public const string NoEnterprise = "Đường dẫn này chưa được gán cho doanh nghiệp nào. Hãy dùng đường link đăng nhập do doanh nghiệp của bạn cung cấp.";

    /// <summary>Lower case host without port and trailing dot, or null when it is not a valid host name.</summary>
    public static string? NormalizeHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return null;
        var h = host.Trim().ToLowerInvariant();
        if (h.StartsWith('[')) return null; // IPv6 literal: never a tenant link
        var colon = h.IndexOf(':');
        if (colon >= 0) h = h[..colon];
        h = h.TrimEnd('.');
        return h.Length is >= 1 and <= 253 && h.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '.' or '-') && !h.StartsWith('.') ? h : null;
    }

    public async Task<TenantSite?> ForHostAsync(string? host)
    {
        var h = NormalizeHost(host);
        var site = h is null ? null : await repo.ByHostAsync(h);
        if (site is null && !string.IsNullOrWhiteSpace(options.DefaultTenantCode)) site = await repo.ByCodeAsync(options.DefaultTenantCode.Trim());
        return site;
    }

    public async Task<TenantSiteDto> DescribeAsync(string? host)
    {
        var site = await ForHostAsync(host);
        return site is { Status: "ACTIVE" } ? new TenantSiteDto(true, site.TenantName) : new TenantSiteDto(false, null);
    }

    /// <summary>The enterprise code to sign in with: the link's; else the one sent (legacy clients); null when there is none.</summary>
    public async Task<string?> TenantCodeAsync(string? host, string? requested)
    {
        var site = await ForHostAsync(host);
        var req = string.IsNullOrWhiteSpace(requested) ? null : requested.Trim();
        if (site is null) return req;
        if (req is not null && !string.Equals(req, site.TenantCode, StringComparison.OrdinalIgnoreCase)) throw new ValidationException(WrongLink);
        return site.TenantCode;
    }
}
