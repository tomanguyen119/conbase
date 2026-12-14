using System.Net;
using System.Net.Mail;
using Conbase.Application.Identity;
using Conbase.Infrastructure.Jobs;
using Microsoft.Extensions.Caching.Memory;

namespace Conbase.Infrastructure.Security;

/// <summary>Cache keys shared with the JWT validation hook in the API (session and security-stamp checks, 15 s).</summary>
public static class SessionCacheKeys
{
    public static string Session(Guid sid) => $"sid:{sid:N}";
    public static string Stamp(long userId) => $"stamp:{userId}";
}

public sealed class MemorySessionStateCache(IMemoryCache cache) : ISessionStateCache
{
    public void InvalidateSession(Guid sessionId) => cache.Remove(SessionCacheKeys.Session(sessionId));
    public void InvalidateUser(long userId) => cache.Remove(SessionCacheKeys.Stamp(userId));
}

/// <summary>
/// Direct SMTP for one-time codes and reset links: these must not sit in core.OutboxMessage, whose bodies are stored in clear.
/// Smtp:PickupDirectory (development only) writes .eml files instead of sending.
/// </summary>
public sealed class SmtpSecurityMailer(SmtpOptions smtp) : ISecurityMailer
{
    public bool Configured => !string.IsNullOrWhiteSpace(smtp.Host) || !string.IsNullOrWhiteSpace(smtp.PickupDirectory);

    public async Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        if (!Configured) throw new InvalidOperationException("SMTP is not configured.");
        using var client = string.IsNullOrWhiteSpace(smtp.PickupDirectory)
            ? new SmtpClient(smtp.Host, smtp.Port) { EnableSsl = smtp.EnableSsl }
            : new SmtpClient { DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory, PickupDirectoryLocation = Directory.CreateDirectory(smtp.PickupDirectory).FullName };
        if (!string.IsNullOrEmpty(smtp.UserName)) client.Credentials = new NetworkCredential(smtp.UserName, smtp.Password);
        using var mail = new MailMessage(smtp.From, to, subject, body) { IsBodyHtml = false };
        try { await client.SendMailAsync(mail, ct); }
        catch (SmtpException)
        {
            // the message (with the code) is never logged; callers report a generic failure
            throw new Conbase.Shared.UpstreamException("EMAIL_SEND_FAILED", "Không gửi được e-mail. Vui lòng thử lại sau.");
        }
    }
}
