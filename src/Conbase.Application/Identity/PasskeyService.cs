using System.Security.Cryptography;
using System.Text;
using Conbase.Application.Abstractions;
using Conbase.Application.Auth;
using Conbase.Shared;

namespace Conbase.Application.Identity;

/// <summary>Passkey (WebAuthn) verification and passwordless sign-in. The private key stays in the authenticator; only the public key is stored.</summary>
public sealed class PasskeyService(
    ISecurityRepository repo, IAuthRepository auth, IClock clock, WebAuthnOptions webAuthn, SecurityPolicyService policies, SessionIssuer issuer,
    SecurityEvents events, LoginFailures failures)
{
    public static string UserHandle(long userId) => Base64Url.Encode(SHA256.HashData(Encoding.UTF8.GetBytes($"conbase-user-handle:{userId}"))[..16]);

    internal async Task<object> AssertionOptionsAsync(string challenge, long? userId, bool requireUv)
    {
        var allow = userId is null ? [] : (await repo.ActivePasskeysAsync(userId.Value))
            .Select(p => new { type = "public-key", id = Base64Url.Encode(p.CredentialId), transports = Transports(p.Transports) }).ToArray<object>();
        return new
        {
            challenge,
            rpId = webAuthn.RpId,
            timeout = webAuthn.TimeoutSeconds * 1000,
            userVerification = requireUv ? "required" : "preferred",
            allowCredentials = allow,
        };
    }

    private static string[] Transports(string? t) => string.IsNullOrEmpty(t) ? [] : t.Split(',', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Verifies an assertion for a known user (second factor). Returns false on any mismatch; a cloned-key signal raises an alert.</summary>
    internal async Task<bool> VerifyForUserAsync(long userId, PasskeyAssertion a, string challenge, bool requireUv, ClientInfo client)
    {
        if (!Base64Url.TryDecode(a.CredentialId, out var credId)) return false;
        var key = await repo.FindPasskeyAsync(credId);
        if (key is null || key.UserId != userId) return false;
        return await VerifyKeyAsync(key, a, challenge, requireUv, client);
    }

    private async Task<bool> VerifyKeyAsync(PasskeyRow key, PasskeyAssertion a, string challenge, bool requireUv, ClientInfo client)
    {
        if (!Base64Url.TryDecode(a.ClientDataJson, out var cd) || !Base64Url.TryDecode(a.AuthenticatorData, out var ad)
            || !Base64Url.TryDecode(a.Signature, out var sig) || !Base64Url.TryDecode(challenge, out var expected)) return false;
        uint count;
        try { count = WebAuthn.VerifyAssertion(cd, ad, sig, expected, webAuthn, key.PublicKey, key.SignCount, requireUv); }
        catch (BusinessRuleException ex) when (ex.Code == "PASSKEY_CLONED")
        {
            var id = await events.WriteAsync(new SecurityEventEntry("PASSKEY_CLONE_SUSPECTED", "BLOCKED", "HIGH", key.TenantId, key.UserId, client.Ip, client.UserAgent,
                Resource: $"passkey:{key.Id}"));
            await events.AlertAsync(key.TenantId, key.UserId, "PASSKEY_CLONED", "HIGH", $"Passkey \"{key.Name}\" có dấu hiệu bị sao chép",
                "Bộ đếm chữ ký không tăng. Hãy xóa passkey này và kiểm tra thiết bị.", id, $"PK_CLONE:{key.Id}");
            return false;
        }
        catch (ValidationException) { return false; }
        catch (FormatException) { return false; }
        catch (CryptographicException) { return false; }
        // counter moves forward atomically: two parallel uses of one assertion cannot both pass
        return await repo.UpdatePasskeyUseAsync(key.Id, key.SignCount, count);
    }

    // ---------------------------------------------------------------- passwordless sign-in

    public async Task<WebAuthnOptionsResponse> LoginOptionsAsync(PasskeyLoginOptionsRequest req, ClientInfo client)
    {
        webAuthn.EnsureConfigured();
        var requestId = Secrets.NewToken(32);
        var challenge = Base64Url.Encode(RandomNumberGenerator.GetBytes(32));
        await repo.InsertChallengeAsync(null, null, ChallengePurpose.WebAuthnAuth, Secrets.Hash(requestId), null, challenge, client.Ip,
            clock.UtcNow.AddSeconds(webAuthn.TimeoutSeconds + 30));
        return new WebAuthnOptionsResponse(requestId, await AssertionOptionsAsync(challenge, null, requireUv: true));
    }

    public async Task<AuthOutcome> LoginAsync(PasskeyLoginRequest req, ClientInfo client)
    {
        var a = req.Assertion ?? throw new UnauthorizedException(LoginFailures.GenericError);
        // single use: the challenge is consumed before anything else, whether the assertion turns out valid or not
        var ch = await repo.AttemptChallengeAsync(Secrets.Hash(a.RequestId ?? ""), ChallengePurpose.WebAuthnAuth, 1);
        if (ch is null || !await repo.ConsumeChallengeAsync(ch.Id) || ch.Payload is null) throw new UnauthorizedException("Yêu cầu đăng nhập passkey đã hết hạn.");
        if (!Base64Url.TryDecode(a.CredentialId, out var credId)) throw new UnauthorizedException(LoginFailures.GenericError);
        var key = await repo.FindPasskeyAsync(credId);
        var user = key is null ? null : await auth.FindByIdAsync(key.UserId);
        var contact = key is null ? null : await repo.ContactAsync(key.UserId);
        if (key is null || user is null || contact is null
            || (!string.IsNullOrWhiteSpace(req.TenantCode) && !string.Equals(contact.TenantCode, req.TenantCode.Trim(), StringComparison.OrdinalIgnoreCase))
            || (a.UserHandle is not null && a.UserHandle != UserHandle(user.Id)))
        {
            await events.WriteAsync(new SecurityEventEntry("PASSKEY_LOGIN_FAILED", "FAILURE", "LOW", key?.TenantId, null, client.Ip, client.UserAgent, Detail: "unknown or mismatched credential"));
            throw new UnauthorizedException(LoginFailures.GenericError);
        }
        failures.EnsureCanSignIn(user);
        var policy = await policies.GetAsync(user.TenantId);
        if (!policy.PasskeyEnabled) throw new UnauthorizedException("Doanh nghiệp không cho phép đăng nhập bằng passkey.");
        if (!await VerifyKeyAsync(key, a, ch.Payload, requireUv: true, client))
        {
            await failures.RecordAsync(user, "PASSKEY_FAILED", client, "PASSKEY_LOGIN_FAILED");
            throw new UnauthorizedException(LoginFailures.GenericError);
        }
        if (!IpRules.Allowed(policy.IpAllowlist, client.Ip))
        {
            await Blocked(user, client);
            throw new UnauthorizedException("Địa chỉ IP hiện tại không được phép đăng nhập theo chính sách doanh nghiệp.");
        }
        await auth.RecordSuccessfulLoginAsync(user.Id, clock.UtcNow);
        // a user-verified passkey is possession + PIN/biometric: it satisfies the second-factor requirement by itself
        return await issuer.IssueAsync(user, AuthMethods.Passkey, MfaMethods.Passkey, client, false, false);
    }

    internal async Task Blocked(LoginUser user, ClientInfo client)
    {
        await auth.WriteLoginLogAsync(user.TenantId, user.Id, user.UserName, false, "IP_NOT_ALLOWED", client.Ip, client.UserAgent);
        await events.WriteAsync(new SecurityEventEntry("LOGIN_IP_BLOCKED", "BLOCKED", "MEDIUM", user.TenantId, user.Id, client.Ip, client.UserAgent));
    }
}

/// <summary>Self-service passkey registration and removal (requires a recent re-authentication).</summary>
public sealed class PasskeyManagementService(
    ISecurityRepository repo, ICurrentUser me, IClock clock, WebAuthnOptions webAuthn, SecurityPolicyService policies, StepUpGuard stepUp,
    MfaService mfa)
{
    public async Task<WebAuthnOptionsResponse> RegisterOptionsAsync()
    {
        webAuthn.EnsureConfigured();
        await stepUp.EnsureAsync();
        var session = await stepUp.CurrentSessionAsync();
        var policy = await policies.GetAsync(me.TenantId);
        if (!policy.PasskeyEnabled) throw new BusinessRuleException("PASSKEY_DISABLED", "Doanh nghiệp không cho phép sử dụng passkey.");
        var contact = await repo.ContactAsync(me.UserId) ?? throw new UnauthorizedException();
        var existing = await repo.ActivePasskeysAsync(me.UserId);
        if (existing.Count >= 10) throw new BusinessRuleException("PASSKEY_LIMIT", "Tối đa 10 passkey cho mỗi tài khoản.");
        var requestId = Secrets.NewToken(32);
        var challenge = Base64Url.Encode(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        await repo.InsertChallengeAsync(me.TenantId, me.UserId, ChallengePurpose.WebAuthnReg, Secrets.Hash(requestId), session.SessionId, challenge, me.IpAddress,
            clock.UtcNow.AddSeconds(webAuthn.TimeoutSeconds + 30));
        return new WebAuthnOptionsResponse(requestId, new
        {
            rp = new { id = webAuthn.RpId, name = webAuthn.RpName },
            user = new { id = PasskeyService.UserHandle(me.UserId), name = $"{contact.UserName}@{contact.TenantCode}", displayName = contact.FullName },
            challenge,
            pubKeyCredParams = new[] { new { type = "public-key", alg = WebAuthn.Es256 }, new { type = "public-key", alg = WebAuthn.Rs256 } },
            timeout = webAuthn.TimeoutSeconds * 1000,
            attestation = "none",
            authenticatorSelection = new { residentKey = "preferred", requireResidentKey = false, userVerification = "preferred" },
            excludeCredentials = existing.Select(p => new { type = "public-key", id = Base64Url.Encode(p.CredentialId) }).ToArray(),
        });
    }

    public async Task<EnrollResult> RegisterAsync(PasskeyAttestation req)
    {
        var session = await stepUp.CurrentSessionAsync();
        var ch = await repo.AttemptChallengeAsync(Secrets.Hash(req.RequestId ?? ""), ChallengePurpose.WebAuthnReg, 1);
        if (ch is null || ch.UserId != me.UserId || ch.SessionId != session.SessionId || ch.Payload is null || !await repo.ConsumeChallengeAsync(ch.Id))
            throw new UnauthorizedException("Yêu cầu đăng ký passkey đã hết hạn. Vui lòng thực hiện lại.");
        if (!Base64Url.TryDecode(req.ClientDataJson, out var cd) || !Base64Url.TryDecode(req.AttestationObject, out var att))
            throw ValidationException.For("credential", "Dữ liệu passkey không hợp lệ.");
        RegisteredCredential cred;
        try { cred = WebAuthn.VerifyRegistration(cd, att, Base64Url.Decode(ch.Payload), webAuthn); }
        catch (FormatException) { throw ValidationException.For("credential", "Dữ liệu passkey không hợp lệ."); }
        catch (System.Security.Cryptography.CryptographicException) { throw ValidationException.For("credential", "Khóa công khai không hợp lệ."); }
        if (await repo.FindPasskeyAsync(cred.CredentialId) is not null)
            throw new ConflictException("Passkey này đã được đăng ký.", "PASSKEY_EXISTS");
        var name = string.IsNullOrWhiteSpace(req.Name) ? "Passkey" : req.Name.Trim();
        if (name.Length > 100) name = name[..100];
        var transports = req.Transports is { Count: > 0 }
            ? string.Join(',', req.Transports.Where(t => t is "usb" or "nfc" or "ble" or "internal" or "hybrid" or "smart-card").Distinct())
            : null;
        await repo.InsertPasskeyAsync(me.TenantId, me.UserId, cred, name, transports);
        var codes = await mfa.EnsureRecoveryCodesAsync();
        await mfa.EnrolledAsync(MfaMethods.Passkey, $"Đã thêm passkey \"{name}\"");
        return new EnrollResult(true, codes);
    }

    public async Task<IReadOnlyList<PasskeyView>> ListAsync() =>
        (await repo.ActivePasskeysAsync(me.UserId)).Select(p => new PasskeyView(p.Id, p.Name, p.CreatedAt, p.LastUsedAt, p.UserVerified)).ToList();

    public async Task DeleteAsync(long id)
    {
        await stepUp.EnsureAsync();
        if ((await repo.ActivePasskeysAsync(me.UserId)).All(p => p.Id != id)) throw new NotFoundException("Passkey", id);
        await mfa.EnsureNotLastFactorAsync(MfaMethods.Passkey, id);
        if (!await repo.RevokePasskeyAsync(me.UserId, id)) throw new NotFoundException("Passkey", id);
        await mfa.ChangedAsync("PASSKEY_REMOVED", "Đã xóa một passkey khỏi tài khoản");
    }
}
