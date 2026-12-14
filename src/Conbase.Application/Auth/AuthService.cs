using Conbase.Application.Abstractions;
using Conbase.Shared;

namespace Conbase.Application.Auth;

public sealed class AuthOptions
{
    public int MaxFailedAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 14;
}

public sealed class AuthService(
    IAuthRepository repo, IPasswordHasher hasher, ITokenService tokens, IClock clock, IDbSession db, AuthOptions options, IAuditService audit)
{
    private const string GenericLoginError = "Thông tin đăng nhập không chính xác.";
    private static string? dummyHash;

    public async Task<TokenResponse> LoginAsync(LoginRequest req, string? ip, string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(req.TenantCode) || string.IsNullOrWhiteSpace(req.UserName) || string.IsNullOrEmpty(req.Password))
            throw new ValidationException("Vui lòng nhập mã doanh nghiệp, tên đăng nhập và mật khẩu.");

        var user = await repo.FindForLoginAsync(req.TenantCode.Trim(), req.UserName.Trim());
        // Always run one PBKDF2 verification so response time does not reveal whether the account exists (anti-enumeration).
        var passwordOk = hasher.Verify(req.Password, user?.PasswordHash ?? (dummyHash ??= hasher.Hash(Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24)))));
        if (user is null)
        {
            var tenantId = await repo.FindTenantIdAsync(req.TenantCode.Trim());
            if (tenantId is not null)
                await repo.WriteLoginLogAsync(tenantId.Value, null, req.UserName, false, "UNKNOWN_USER", ip, userAgent);
            throw new UnauthorizedException(GenericLoginError);
        }

        var now = clock.UtcNow;
        // Account state is only disclosed to someone who proved the password; everyone else gets the same generic answer.
        if (user.TenantStatus != "ACTIVE" || user.Status != "ACTIVE" || user.IsLocked)
        {
            await repo.WriteLoginLogAsync(user.TenantId, user.Id, user.UserName, false, "ACCOUNT_DISABLED", ip, userAgent);
            throw new UnauthorizedException(passwordOk ? "Tài khoản đã bị khóa hoặc ngừng hoạt động." : GenericLoginError);
        }
        if (user.LockoutEndAt is { } end && end > now)
        {
            await repo.WriteLoginLogAsync(user.TenantId, user.Id, user.UserName, false, "LOCKED_OUT", ip, userAgent);
            throw new UnauthorizedException(passwordOk
                ? $"Tài khoản tạm khóa do đăng nhập sai nhiều lần. Thử lại sau {Math.Ceiling((end - now).TotalMinutes)} phút."
                : GenericLoginError);
        }
        if (!passwordOk)
        {
            var failed = user.FailedLoginCount + 1;
            DateTime? lockout = failed >= options.MaxFailedAttempts ? now.AddMinutes(options.LockoutMinutes) : null;
            await repo.RecordFailedLoginAsync(user.Id, lockout is null ? failed : 0, lockout);
            await repo.WriteLoginLogAsync(user.TenantId, user.Id, user.UserName, false, "BAD_PASSWORD", ip, userAgent);
            throw new UnauthorizedException(GenericLoginError);
        }

        await repo.RecordSuccessfulLoginAsync(user.Id, now);
        await repo.WriteLoginLogAsync(user.TenantId, user.Id, user.UserName, true, null, ip, userAgent);
        return await IssueAsync(user, Guid.NewGuid(), ip);
    }

    /// <summary>Refresh-token rotation with reuse detection: presenting a revoked token revokes the whole family.</summary>
    public async Task<TokenResponse> RefreshAsync(string refreshToken, string? ip)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) throw new UnauthorizedException();
        var hash = tokens.HashRefreshToken(refreshToken);
        var stored = await repo.FindRefreshTokenAsync(hash) ?? throw new UnauthorizedException();

        if (stored.RevokedAt is not null)
        {
            await repo.RevokeFamilyAsync(stored.FamilyId, "REUSE_DETECTED");
            throw new UnauthorizedException("Phát hiện refresh token bị tái sử dụng. Vui lòng đăng nhập lại.");
        }
        if (stored.ExpiresAt <= clock.UtcNow) throw new UnauthorizedException("Phiên đăng nhập đã hết hạn.");

        var user = await repo.FindByIdAsync(stored.UserId);
        if (user is null || user.Status != "ACTIVE" || user.IsLocked || user.TenantStatus != "ACTIVE")
        {
            await repo.RevokeFamilyAsync(stored.FamilyId, "USER_DISABLED");
            throw new UnauthorizedException();
        }

        return await db.InTransactionAsync(async () =>
        {
            var (plain, newHash) = tokens.CreateRefreshToken();
            var expires = clock.UtcNow.AddDays(options.RefreshTokenDays);
            var newId = await repo.InsertRefreshTokenAsync(user.TenantId, user.Id, newHash, stored.FamilyId, expires, ip);
            if (!await repo.TryRevokeRefreshTokenAsync(stored.Id, "ROTATED", newId))
                throw new UnauthorizedException("Refresh token đã được sử dụng.");
            var access = tokens.CreateAccessToken(user.Id, user.TenantId, user.UserName, user.IsTenantAdmin, user.SecurityStamp);
            return new TokenResponse(access.Token, access.ExpiresAt, plain, expires);
        });
    }

    public async Task LogoutAsync(string refreshToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return;
        var stored = await repo.FindRefreshTokenAsync(tokens.HashRefreshToken(refreshToken));
        if (stored is not null) await repo.RevokeFamilyAsync(stored.FamilyId, "LOGOUT");
    }

    public async Task<MeResponse> MeAsync(long userId) =>
        await repo.GetMeAsync(userId) ?? throw new UnauthorizedException();

    public async Task ChangePasswordAsync(long userId, ChangePasswordRequest req)
    {
        var user = await repo.FindByIdAsync(userId) ?? throw new UnauthorizedException();
        if (!hasher.Verify(req.CurrentPassword, user.PasswordHash))
            throw ValidationException.For("currentPassword", "Mật khẩu hiện tại không đúng.");
        PasswordPolicy.Validate(req.NewPassword, "newPassword");
        await db.InTransactionAsync(async () =>
        {
            await repo.UpdatePasswordAsync(userId, hasher.Hash(req.NewPassword));
            await repo.RevokeAllForUserAsync(userId, "PASSWORD_CHANGED");
            await audit.WriteAsync("CHANGE_PASSWORD", "core.AppUser", userId, null, null);
        });
    }

    private async Task<TokenResponse> IssueAsync(LoginUser user, Guid family, string? ip)
    {
        var access = tokens.CreateAccessToken(user.Id, user.TenantId, user.UserName, user.IsTenantAdmin, user.SecurityStamp);
        var (plain, hash) = tokens.CreateRefreshToken();
        var expires = clock.UtcNow.AddDays(options.RefreshTokenDays);
        await repo.InsertRefreshTokenAsync(user.TenantId, user.Id, hash, family, expires, ip);
        return new TokenResponse(access.Token, access.ExpiresAt, plain, expires);
    }
}

public static class PasswordPolicy
{
    public static void Validate(string? password, string field = "password")
    {
        if (string.IsNullOrEmpty(password) || password.Length < 10 || !password.Any(char.IsUpper) || !password.Any(char.IsLower)
            || !password.Any(char.IsDigit) || password.All(char.IsLetterOrDigit))
            throw ValidationException.For(field, "Mật khẩu tối thiểu 10 ký tự, gồm chữ hoa, chữ thường, chữ số và ký tự đặc biệt.");
    }
}
