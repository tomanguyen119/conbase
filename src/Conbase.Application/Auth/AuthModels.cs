namespace Conbase.Application.Auth;

/// <summary>TenantCode is optional since V083: the enterprise comes from the link (TenantSiteResolver).</summary>
public sealed record LoginRequest(string? TenantCode, string UserName, string Password);
public sealed record RefreshRequest(string RefreshToken);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record TokenResponse(string AccessToken, DateTime AccessTokenExpiresAt, string RefreshToken, DateTime RefreshTokenExpiresAt);

public sealed record CompanyAccess(long Id, string CompanyCode, string CompanyName, bool IsDefault);

public sealed record MeResponse(
    long UserId, long TenantId, string TenantCode, string UserName, string FullName, string Email, string UserType,
    bool IsTenantAdmin, bool MustChangePassword, IReadOnlyList<CompanyAccess> Companies, IReadOnlyList<string> Permissions,
    bool MfaEnrollRequired = false);

public sealed class LoginUser
{
    public long Id { get; init; }
    public long TenantId { get; init; }
    public string TenantStatus { get; init; } = "";
    public string UserName { get; init; } = "";
    public string PasswordHash { get; init; } = "";
    public string Status { get; init; } = "";
    public bool IsTenantAdmin { get; init; }
    public bool IsLocked { get; init; }
    public int FailedLoginCount { get; init; }
    public DateTime? LockoutEndAt { get; init; }
    public Guid SecurityStamp { get; init; }
}

public sealed class StoredRefreshToken
{
    public long Id { get; init; }
    public long TenantId { get; init; }
    public long UserId { get; init; }
    public Guid FamilyId { get; init; }
    public DateTime ExpiresAt { get; init; }
    public DateTime? RevokedAt { get; init; }
    public string? RevokedReason { get; init; }
}

public interface IAuthRepository
{
    Task<LoginUser?> FindForLoginAsync(string tenantCode, string userNameOrEmail);
    Task<LoginUser?> FindByIdAsync(long userId);
    Task RecordFailedLoginAsync(long userId, int failedCount, DateTime? lockoutEndAt);
    Task RecordSuccessfulLoginAsync(long userId, DateTime at);
    Task WriteLoginLogAsync(long tenantId, long? userId, string userName, bool success, string? reason, string? ip, string? userAgent);
    Task<long?> FindTenantIdAsync(string tenantCode);
    Task<long> InsertRefreshTokenAsync(long tenantId, long userId, string hash, Guid familyId, DateTime expiresAt, string? ip);
    Task<StoredRefreshToken?> FindRefreshTokenAsync(string hash);
    /// <summary>Atomically revokes the token if still active. Returns false if it was already revoked (reuse).</summary>
    Task<bool> TryRevokeRefreshTokenAsync(long id, string reason, long? replacedById);
    Task RevokeFamilyAsync(Guid familyId, string reason);
    Task RevokeAllForUserAsync(long userId, string reason);
    Task<MeResponse?> GetMeAsync(long userId);
    Task UpdatePasswordAsync(long userId, string hash);
}
