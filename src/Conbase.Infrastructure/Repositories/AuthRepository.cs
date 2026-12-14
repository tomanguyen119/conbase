using Conbase.Application.Abstractions;
using Conbase.Application.Auth;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

public sealed class AuthRepository(IDbSession db) : RepositoryBase(db), IAuthRepository
{
    private const string UserSelect = """
        SELECT u.Id, u.TenantId, t.Status AS TenantStatus, u.UserName, u.PasswordHash, u.Status, u.IsTenantAdmin, u.IsLocked,
               u.FailedLoginCount, u.LockoutEndAt, u.SecurityStamp
        FROM core.AppUser u JOIN core.Tenant t ON t.Id = u.TenantId
        """;

    public Task<LoginUser?> FindForLoginAsync(string tenantCode, string userNameOrEmail) =>
        FirstAsync<LoginUser>($"{UserSelect} WHERE t.TenantCode = @tenantCode AND u.IsDeleted = 0 AND u.UserType <> N'SYSTEM' AND (u.UserName = @userNameOrEmail OR u.NormalizedEmail = UPPER(@userNameOrEmail))",
            new { tenantCode, userNameOrEmail });

    public Task<LoginUser?> FindByIdAsync(long userId) =>
        FirstAsync<LoginUser>($"{UserSelect} WHERE u.Id = @userId AND u.IsDeleted = 0 AND u.UserType <> N'SYSTEM'", new { userId });

    public Task RecordFailedLoginAsync(long userId, int failedCount, DateTime? lockoutEndAt) =>
        ExecAsync("UPDATE core.AppUser SET FailedLoginCount = @failedCount, LockoutEndAt = @lockoutEndAt WHERE Id = @userId", new { userId, failedCount, lockoutEndAt });

    public Task RecordSuccessfulLoginAsync(long userId, DateTime at) =>
        ExecAsync("UPDATE core.AppUser SET FailedLoginCount = 0, LockoutEndAt = NULL, LastLoginAt = @at WHERE Id = @userId", new { userId, at });

    public Task WriteLoginLogAsync(long tenantId, long? userId, string userName, bool success, string? reason, string? ip, string? userAgent) =>
        ExecAsync("""
            INSERT core.LoginLog(TenantId, UserId, UserName, IsSuccess, FailureReason, IpAddress, UserAgent)
            VALUES (@tenantId, @userId, LEFT(@userName, 255), @success, @reason, LEFT(@ip, 64), LEFT(@userAgent, 500))
            """, new { tenantId, userId, userName, success, reason, ip, userAgent });

    public Task<long?> FindTenantIdAsync(string tenantCode) =>
        FirstAsync<long?>("SELECT Id FROM core.Tenant WHERE TenantCode = @tenantCode", new { tenantCode });

    public Task<long> InsertRefreshTokenAsync(long tenantId, long userId, string hash, Guid familyId, DateTime expiresAt, string? ip) =>
        ScalarAsync<long>("""
            INSERT core.RefreshToken(TenantId, UserId, TokenHash, FamilyId, ExpiresAt, CreatedByIp)
            OUTPUT inserted.Id VALUES (@tenantId, @userId, @hash, @familyId, @expiresAt, LEFT(@ip, 64))
            """, new { tenantId, userId, hash, familyId, expiresAt, ip });

    public Task<StoredRefreshToken?> FindRefreshTokenAsync(string hash) =>
        FirstAsync<StoredRefreshToken>("SELECT Id, TenantId, UserId, FamilyId, ExpiresAt, RevokedAt, RevokedReason FROM core.RefreshToken WHERE TokenHash = @hash", new { hash });

    public async Task<bool> TryRevokeRefreshTokenAsync(long id, string reason, long? replacedById) =>
        await ExecAsync("""
            UPDATE core.RefreshToken SET RevokedAt = sysutcdatetime(), RevokedReason = @reason, ReplacedByTokenId = @replacedById
            WHERE Id = @id AND RevokedAt IS NULL
            """, new { id, reason, replacedById }) == 1;

    public Task RevokeFamilyAsync(Guid familyId, string reason) =>
        ExecAsync("UPDATE core.RefreshToken SET RevokedAt = sysutcdatetime(), RevokedReason = @reason WHERE FamilyId = @familyId AND RevokedAt IS NULL",
            new { familyId, reason });

    public Task RevokeAllForUserAsync(long userId, string reason) =>
        ExecAsync("UPDATE core.RefreshToken SET RevokedAt = sysutcdatetime(), RevokedReason = @reason WHERE UserId = @userId AND RevokedAt IS NULL",
            new { userId, reason });

    private sealed record MeRow(long UserId, long TenantId, string TenantCode, string UserName, string FullName, string Email, string UserType,
        bool IsTenantAdmin, bool MustChangePassword);

    public async Task<MeResponse?> GetMeAsync(long userId)
    {
        using var grid = await MultiAsync("""
            SELECT u.Id AS UserId, u.TenantId, t.TenantCode, u.UserName, u.FullName, u.Email, u.UserType, u.IsTenantAdmin, u.MustChangePassword
            FROM core.AppUser u JOIN core.Tenant t ON t.Id = u.TenantId WHERE u.Id = @userId AND u.IsDeleted = 0;
            SELECT c.Id, c.CompanyCode, c.CompanyName, uc.IsDefault
            FROM core.UserCompany uc JOIN core.Company c ON c.Id = uc.CompanyId
            WHERE uc.UserId = @userId AND c.IsDeleted = 0 AND c.Status = N'ACTIVE' ORDER BY uc.IsDefault DESC, c.CompanyName;
            """, new { userId });
        var row = await grid.ReadFirstOrDefaultAsync<MeRow>();
        if (row is null) return null;
        var companies = (await grid.ReadAsync<CompanyAccess>()).ToList();
        return new MeResponse(row.UserId, row.TenantId, row.TenantCode, row.UserName, row.FullName, row.Email, row.UserType, row.IsTenantAdmin,
            row.MustChangePassword, companies, []);
    }

    public Task UpdatePasswordAsync(long userId, string hash) =>
        ExecAsync("UPDATE core.AppUser SET PasswordHash = @hash, MustChangePassword = 0, SecurityStamp = NEWID(), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @userId",
            new { userId, hash });
}
