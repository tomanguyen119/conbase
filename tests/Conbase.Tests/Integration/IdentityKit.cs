using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Conbase.Application.Identity;
using Conbase.Infrastructure.Bootstrap;
using Conbase.Infrastructure.Security;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

public sealed record WebAuthnOptionsDto(string RequestId, JsonElement PublicKey)
{
    public string Challenge => PublicKey.GetProperty("challenge").GetString()!;
}

public sealed record OverviewDto(bool TotpEnabled, bool EmailOtpEnabled, int PasskeyCount, int RecoveryCodesRemaining, bool MfaRequiredByPolicy,
    bool MfaEnrollRequired, int ActiveSessions, int Devices, int OpenAlerts);

/// <summary>Helpers for identity tests: isolated tenants, sign-in with a second factor, TOTP codes and a software passkey authenticator.</summary>
public static class IdentityKit
{
    public const string Origin = "https://conbase.test", RpId = "conbase.test";

    /// <summary>Provisions a separate tenant (B) with its own admin, exactly like the first-tenant bootstrap.</summary>
    public static async Task<(ApiClient Admin, string TenantCode, long TenantId)> NewTenantAsync(ConbaseFactory f)
    {
        var code = TestData.Unique("TB");
        await using var conn = new SqlConnection(f.ConnectionString);
        await conn.OpenAsync();
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync();
        var tenantId = await conn.ExecuteScalarAsync<long>("INSERT core.Tenant(TenantCode, TenantName) OUTPUT inserted.Id VALUES (@code, N'Tenant ' + @code)", new { code }, tx);
        var vnd = await conn.ExecuteScalarAsync<long>("SELECT Id FROM core.Currency WHERE CurrencyCode = 'VND'", transaction: tx);
        var companyId = await conn.ExecuteScalarAsync<long>(
            "INSERT core.Company(TenantId, CompanyCode, CompanyName, BaseCurrencyId) OUTPUT inserted.Id VALUES (@tenantId, N'HQ', N'Công ty ' + @code, @vnd)",
            new { tenantId, code, vnd }, tx);
        var email = $"admin@{code.ToLowerInvariant()}.test";
        var adminId = await conn.ExecuteScalarAsync<long>("""
            INSERT core.AppUser(TenantId, UserName, Email, NormalizedEmail, PasswordHash, FullName, UserType, DefaultCompanyId, IsTenantAdmin, MustChangePassword)
            OUTPUT inserted.Id VALUES (@tenantId, N'admin', @email, UPPER(@email), @hash, N'Quản trị B', N'INTERNAL', @companyId, 1, 0)
            """, new { tenantId, email, hash = new Pbkdf2PasswordHasher().Hash(ConbaseFactory.AdminPassword), companyId }, tx);
        await conn.ExecuteAsync("INSERT core.UserCompany(TenantId, UserId, CompanyId, IsDefault) VALUES (@tenantId, @adminId, @companyId, 1)",
            new { tenantId, adminId, companyId }, tx);
        await Bootstrapper.CreateTenantDefaultsAsync(conn, tx, tenantId, adminId);
        await tx.CommitAsync();
        return (await f.LoginAsync("admin", ConbaseFactory.AdminPassword, code), code, tenantId);
    }

    public static async Task<ApiClient.Result<LoginResponse>> PasswordLoginAsync(ApiClient api, string tenant, string user, string password = TestData.Password) =>
        await api.PostAsync<LoginResponse>("/api/auth/login", new { tenantCode = tenant, userName = user, password });

    public static void Use(ApiClient api, LoginResponse r)
    {
        Assert.NotNull(r.AccessToken);
        api.UseTokens(new Tokens(r.AccessToken!, r.AccessTokenExpiresAt!.Value, r.RefreshToken ?? "", r.RefreshTokenExpiresAt!.Value));
    }

    public static async Task<ApiClient> SignInAsync(ConbaseFactory f, string tenant, string user, string password = TestData.Password)
    {
        var api = new ApiClient(f.CreateClient());
        var r = await api.OkAsync(PasswordLoginAsync(api, tenant, user, password));
        Assert.False(r.MfaRequired);
        Use(api, r);
        return api;
    }

    public static string TotpCode(string secret, int offsetSteps = 0) =>
        Totp.Code(Base32.Decode(secret), Totp.StepAt(DateTime.UtcNow) + offsetSteps);

    public static async Task<long?> LastTotpStepAsync(ConbaseFactory f, long userId)
    {
        await using var db = f.OpenDb();
        return await db.ExecuteScalarAsync<long?>("SELECT TotpLastStep FROM sec.UserMfa WHERE UserId = @userId", new { userId });
    }

    /// <summary>A TOTP code for a step after the last accepted one (codes are single use).</summary>
    public static async Task<string> FreshTotpAsync(ConbaseFactory f, long userId, string secret)
    {
        var last = await LastTotpStepAsync(f, userId) ?? 0;
        var step = Math.Max(Totp.StepAt(DateTime.UtcNow), last + 1);
        Assert.True(step <= Totp.StepAt(DateTime.UtcNow) + 1, "no unused TOTP step inside the verification window");
        return Totp.Code(Base32.Decode(secret), step);
    }

    public static async Task<(string Secret, IReadOnlyList<string> RecoveryCodes)> EnableTotpAsync(ApiClient api)
    {
        var setup = await api.OkAsync(api.PostAsync<TotpSetupResponse>("/api/security/me/totp/setup", null));
        var done = await api.OkAsync(api.PostAsync<EnrollResult>("/api/security/me/totp/confirm", new { code = TotpCode(setup.Secret) }));
        return (setup.Secret, done.RecoveryCodes ?? []);
    }

    public static async Task ExpireStepUpAsync(ConbaseFactory f, long userId)
    {
        await using var db = f.OpenDb();
        await db.ExecuteAsync("UPDATE sec.UserSession SET StepUpUntil = DATEADD(MINUTE, -1, sysutcdatetime()) WHERE UserId = @userId", new { userId });
    }

    public static async Task<T> ScalarAsync<T>(ConbaseFactory f, string sql, object? p = null)
    {
        await using var db = f.OpenDb();
        return (await db.ExecuteScalarAsync<T>(sql, p))!;
    }
}

/// <summary>Minimal CBOR writer for the software authenticator.</summary>
public sealed class CborWriterLite
{
    private readonly MemoryStream _s = new();
    public byte[] ToArray() => _s.ToArray();

    private void Head(int major, ulong value)
    {
        var m = (byte)(major << 5);
        if (value < 24) _s.WriteByte((byte)(m | (byte)value));
        else if (value <= byte.MaxValue) { _s.WriteByte((byte)(m | 24)); _s.WriteByte((byte)value); }
        else if (value <= ushort.MaxValue) { _s.WriteByte((byte)(m | 25)); _s.WriteByte((byte)(value >> 8)); _s.WriteByte((byte)value); }
        else { _s.WriteByte((byte)(m | 26)); for (var i = 3; i >= 0; i--) _s.WriteByte((byte)(value >> (8 * i))); }
    }

    public CborWriterLite Int(long v) { if (v >= 0) Head(0, (ulong)v); else Head(1, (ulong)(-1 - v)); return this; }
    public CborWriterLite Bytes(byte[] b) { Head(2, (ulong)b.Length); _s.Write(b); return this; }
    public CborWriterLite Text(string t) { var b = Encoding.UTF8.GetBytes(t); Head(3, (ulong)b.Length); _s.Write(b); return this; }
    public CborWriterLite Map(int n) { Head(5, (ulong)n); return this; }
}

/// <summary>Software passkey (ES256). The private key stays in this object, as it would in a real authenticator.</summary>
public sealed class SoftAuthenticator
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public byte[] CredentialId { get; } = RandomNumberGenerator.GetBytes(32);
    public uint Counter { get; set; }
    public string Origin { get; set; } = IdentityKit.Origin;
    public string RpId { get; set; } = IdentityKit.RpId;
    public string? UserHandle { get; private set; }

    private byte[] ClientData(string type, string challenge) =>
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { type, challenge, origin = Origin, crossOrigin = false }));

    public object Register(WebAuthnOptionsDto options, string name = "Khóa thử nghiệm")
    {
        UserHandle = options.PublicKey.GetProperty("user").GetProperty("id").GetString();
        var p = _key.ExportParameters(false);
        var cose = new CborWriterLite().Map(5).Int(1).Int(2).Int(3).Int(-7).Int(-1).Int(1).Int(-2).Bytes(p.Q.X!).Int(-3).Bytes(p.Q.Y!).ToArray();
        var authData = new List<byte>();
        authData.AddRange(SHA256.HashData(Encoding.UTF8.GetBytes(RpId)));
        authData.Add(0x45); // UP | UV | AT
        authData.AddRange(BigEndian(Counter));
        authData.AddRange(new byte[16]);
        authData.Add((byte)(CredentialId.Length >> 8));
        authData.Add((byte)CredentialId.Length);
        authData.AddRange(CredentialId);
        authData.AddRange(cose);
        var att = new CborWriterLite().Map(3).Text("fmt").Text("none").Text("attStmt").Map(0).Text("authData").Bytes([.. authData]).ToArray();
        return new
        {
            requestId = options.RequestId, name,
            clientDataJson = Base64Url.Encode(ClientData("webauthn.create", options.Challenge)),
            attestationObject = Base64Url.Encode(att), transports = new[] { "internal" },
        };
    }

    public PasskeyAssertion Assert(string requestId, string challenge, bool userVerified = true, bool bumpCounter = true)
    {
        if (bumpCounter) Counter++;
        var authData = new List<byte>();
        authData.AddRange(SHA256.HashData(Encoding.UTF8.GetBytes(RpId)));
        authData.Add((byte)(0x01 | (userVerified ? 0x04 : 0)));
        authData.AddRange(BigEndian(Counter));
        var ad = authData.ToArray();
        var cd = ClientData("webauthn.get", challenge);
        var sig = _key.SignData([.. ad, .. SHA256.HashData(cd)], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return new PasskeyAssertion(requestId, Base64Url.Encode(CredentialId), Base64Url.Encode(cd), Base64Url.Encode(ad), Base64Url.Encode(sig), UserHandle);
    }

    private static byte[] BigEndian(uint v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
}
