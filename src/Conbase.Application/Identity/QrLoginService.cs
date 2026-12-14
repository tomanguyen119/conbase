using System.Security.Cryptography;
using Conbase.Application.Abstractions;
using Conbase.Application.Auth;
using Conbase.Shared;

namespace Conbase.Application.Identity;

/// <summary>
/// Desktop sign-in approved from a signed-in phone.
///  - The QR carries only a random one-time code (256-bit, stored hashed). No token ever goes into the QR, a URL or a log.
///  - The desktop polls with a separate secret it never displays; only that holder receives the new session (fixation / login-CSRF safe).
///  - The phone must bind the request (first scanner wins), pick the number shown on the desktop, and approve explicitly.
///  - Every transition is a conditional UPDATE: approve, reject, cancel, expire and consume cannot race into a double sign-in.
///  - The new session belongs to the approving account's tenant; a tenant hint typed on the desktop must match.
/// </summary>
public sealed class QrLoginService(
    ISecurityRepository repo, IAuthRepository auth, ICurrentUser me, IClock clock, IdentityOptions options, SecurityPolicyService policies,
    SessionIssuer issuer, SecurityEvents events, LoginFailures failures, StepUpGuard stepUp)
{
    public const string Pending = "PENDING", Scanned = "SCANNED", Approved = "APPROVED", Rejected = "REJECTED", Expired = "EXPIRED",
        Consumed = "CONSUMED", Cancelled = "CANCELLED";

    // ---------------------------------------------------------------- desktop (anonymous)

    public async Task<QrStartResponse> StartAsync(QrStartRequest req, ClientInfo client)
    {
        var now = clock.UtcNow;
        if (await repo.CountRecentQrAsync(client.Ip, now.AddMinutes(-10)) >= options.QrStartsPerIpPer10Min)
            throw new BusinessRuleException("RATE_LIMITED", "Quá nhiều yêu cầu đăng nhập bằng QR từ địa chỉ này. Vui lòng thử lại sau.");
        var tenant = string.IsNullOrWhiteSpace(req.TenantCode) ? null : req.TenantCode.Trim();
        if (tenant is { Length: > 50 }) throw ValidationException.For("tenantCode", "Mã doanh nghiệp không hợp lệ.");
        var code = Secrets.NewToken(32);
        var poll = Secrets.NewToken(32);
        var match = RandomNumberGenerator.GetInt32(10, 100);
        var expires = now.AddSeconds(options.QrLifetimeSeconds);
        await repo.InsertQrAsync(Secrets.Hash(code), Secrets.Hash(poll), match, tenant, client.Ip, client.UserAgent, expires);
        return new QrStartResponse(code, poll, match, expires, options.QrLifetimeSeconds);
    }

    public async Task<(QrPollResponse Response, string? DeviceKey)> PollAsync(QrPollRequest req, ClientInfo client)
    {
        var qr = await FindByPollAsync(req.PollSecret);
        if (qr.Status is Pending or Scanned or Approved && qr.ExpiresAt <= clock.UtcNow)
        {
            await repo.ExpireQrAsync(qr.Id);
            return (new QrPollResponse(Expired, null), null);
        }
        if (qr.Status != Approved) return (new QrPollResponse(qr.Status, null), null);

        var user = await auth.FindByIdAsync(qr.ApprovedByUserId!.Value);
        if (user is null || user.TenantId != qr.ApprovedTenantId) throw new UnauthorizedException();
        failures.EnsureCanSignIn(user);
        var policy = await policies.GetAsync(user.TenantId);
        if (!policy.QrLoginEnabled || !IpRules.Allowed(policy.IpAllowlist, client.Ip))
        {
            await repo.RejectQrAsync(qr.Id, user.Id);
            await events.WriteAsync(new SecurityEventEntry("QR_LOGIN_BLOCKED", "BLOCKED", "MEDIUM", user.TenantId, user.Id, client.Ip, client.UserAgent,
                Detail: policy.QrLoginEnabled ? "ip not allowed" : "qr login disabled"));
            return (new QrPollResponse(Rejected, null), null);
        }
        // exactly once: a second poll (or a replayed poll secret) finds CONSUMED and gets no tokens
        var sid = Guid.NewGuid();
        if (!await repo.ConsumeQrAsync(qr.Id, sid)) return (new QrPollResponse(Consumed, null), null);
        var outcome = await issuer.IssueAsync(user, AuthMethods.Qr, MfaMethods.Qr, client, false, false);
        await events.WriteAsync(new SecurityEventEntry("QR_LOGIN_CONSUMED", "SUCCESS", "INFO", user.TenantId, user.Id, client.Ip, client.UserAgent,
            SessionId: qr.ApproverSessionId, Resource: $"qr:{qr.Id}"));
        return (new QrPollResponse(Consumed, outcome.Response), outcome.DeviceKey);
    }

    public async Task<string> CancelAsync(QrPollRequest req)
    {
        var qr = await FindByPollAsync(req.PollSecret);
        return await repo.CancelQrAsync(qr.Id) ? Cancelled : qr.Status;
    }

    private async Task<QrRow> FindByPollAsync(string? pollSecret)
    {
        if (string.IsNullOrWhiteSpace(pollSecret) || pollSecret.Length > 100) throw new UnauthorizedException("Yêu cầu đăng nhập QR không hợp lệ.");
        return await repo.FindQrByPollAsync(Secrets.Hash(pollSecret)) ?? throw new UnauthorizedException("Yêu cầu đăng nhập QR không hợp lệ.");
    }

    // ---------------------------------------------------------------- phone (signed in)

    public async Task<QrScanResponse> ScanAsync(QrCodeRequest req)
    {
        var (qr, _) = await LoadForPhoneAsync(req.Code);
        if (qr.ScannedByUserId is not null && qr.ScannedByUserId != me.UserId)
        {
            await Event("QR_SCAN_CONFLICT", "BLOCKED", "MEDIUM", qr, "already bound to another account");
            throw new ConflictException("Mã QR này đã được quét bởi tài khoản khác. Hãy tạo mã mới trên máy tính.", "QR_ALREADY_SCANNED");
        }
        if (!await repo.ScanQrAsync(qr.Id, me.UserId, options.QrMaxScans))
            throw new BusinessRuleException("QR_INVALID", "Mã QR đã hết hạn, đã dùng hoặc quét quá số lần cho phép.");
        await Event("QR_SCANNED", "SUCCESS", "INFO", qr, null);
        // three choices, one correct: approving requires looking at the desktop screen (stops blind or phished approvals)
        var choices = new HashSet<int> { qr.MatchNumber };
        while (choices.Count < 3) choices.Add(RandomNumberGenerator.GetInt32(10, 100));
        var shuffled = choices.OrderBy(_ => RandomNumberGenerator.GetInt32(int.MaxValue)).ToList();
        return new QrScanResponse(qr.RequestIp, qr.RequestUserAgent is null ? null : DeviceNames.Parse(qr.RequestUserAgent).Name, qr.CreatedAt, qr.ExpiresAt, shuffled);
    }

    public async Task ApproveAsync(QrApproveRequest req)
    {
        var (qr, _) = await LoadForPhoneAsync(req.Code);
        var session = await stepUp.CurrentSessionAsync();
        if (qr.Status != Scanned || qr.ScannedByUserId != me.UserId)
            throw new BusinessRuleException("QR_NOT_SCANNED", "Hãy quét mã QR bằng tài khoản này trước khi xác nhận.");
        if (req.MatchNumber != qr.MatchNumber)
        {
            await repo.RejectQrAsync(qr.Id, me.UserId);
            var id = await Event("QR_MATCH_FAILED", "BLOCKED", "HIGH", qr, "wrong number chosen");
            await events.AlertAsync(me.TenantId, me.UserId, "QR_MATCH_FAILED", "HIGH", "Xác nhận đăng nhập QR bị từ chối: chọn sai số",
                $"Yêu cầu đăng nhập từ IP {qr.RequestIp ?? "không rõ"} đã bị hủy. Nếu bạn không quét mã này theo ý mình, có thể bạn đang bị lừa đảo.", id, $"QR_MATCH:{qr.Id}");
            throw new BusinessRuleException("QR_MATCH_FAILED", "Số xác nhận không khớp. Yêu cầu đăng nhập đã bị hủy để bảo vệ tài khoản.");
        }
        // the desktop gets a short window to collect the approved sign-in
        if (!await repo.ApproveQrAsync(qr.Id, me.UserId, me.TenantId, session.SessionId, req.MatchNumber, clock.UtcNow.AddSeconds(30)))
            throw new BusinessRuleException("QR_INVALID", "Mã QR đã hết hạn hoặc đã được xử lý.");
        await Event("QR_APPROVED", "SUCCESS", "LOW", qr, null);
    }

    public async Task RejectAsync(QrCodeRequest req)
    {
        var (qr, _) = await LoadForPhoneAsync(req.Code);
        if (!await repo.RejectQrAsync(qr.Id, me.UserId)) throw new BusinessRuleException("QR_INVALID", "Mã QR đã hết hạn hoặc đã được xử lý.");
        await Event("QR_REJECTED", "SUCCESS", "LOW", qr, null);
    }

    private async Task<(QrRow Qr, UserContact Contact)> LoadForPhoneAsync(string? code)
    {
        // the code is a 256-bit random value looked up by hash: guessing or enumerating codes is not feasible
        if (string.IsNullOrWhiteSpace(code) || code.Length > 100) throw new BusinessRuleException("QR_INVALID", "Mã QR không hợp lệ.");
        var qr = await repo.FindQrByCodeAsync(Secrets.Hash(code.Trim()));
        if (qr is null) throw new BusinessRuleException("QR_INVALID", "Mã QR không hợp lệ hoặc đã hết hạn.");
        if (qr.Status is not (Pending or Scanned) || qr.ExpiresAt <= clock.UtcNow)
        {
            if (qr.Status is Pending or Scanned) await repo.ExpireQrAsync(qr.Id);
            throw new BusinessRuleException("QR_INVALID", "Mã QR đã hết hạn hoặc đã được xử lý.");
        }
        var contact = await repo.ContactAsync(me.UserId) ?? throw new UnauthorizedException();
        if (contact.UserType == "CLIENT") throw new ForbiddenException("Tài khoản cổng chủ đầu tư không dùng đăng nhập QR.");
        var policy = await policies.GetAsync(me.TenantId);
        if (!policy.QrLoginEnabled) throw new BusinessRuleException("QR_DISABLED", "Doanh nghiệp không cho phép đăng nhập bằng QR.");
        if (qr.TenantCode is not null && !string.Equals(qr.TenantCode, contact.TenantCode, StringComparison.OrdinalIgnoreCase))
        {
            await Event("QR_WRONG_TENANT", "BLOCKED", "MEDIUM", qr, "tenant hint mismatch");
            throw new BusinessRuleException("QR_WRONG_TENANT", "Yêu cầu đăng nhập này dành cho doanh nghiệp khác.");
        }
        return (qr, contact);
    }

    private Task<long> Event(string type, string result, string risk, QrRow qr, string? detail) =>
        events.WriteAsync(new SecurityEventEntry(type, result, risk, me.TenantId, me.UserId, me.IpAddress, SessionId: me.SessionId,
            Resource: $"qr:{qr.Id}", Detail: detail is null ? $"desktop ip {qr.RequestIp}" : $"{detail}; desktop ip {qr.RequestIp}"));
}
