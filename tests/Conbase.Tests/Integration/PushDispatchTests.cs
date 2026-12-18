using System.Net;
using System.Security.Cryptography;
using System.Text;
using Conbase.Application.Notifications;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Jobs;
using Conbase.Infrastructure.Services;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>V095 – the Web Push dispatcher against the real database (runtime login) and a stand-in push service.</summary>
[Collection("api")]
public class PushDispatchTests(ConbaseFactory f)
{
    private sealed class FakePushService(Func<HttpRequestMessage, HttpStatusCode> answer) : HttpMessageHandler
    {
        public readonly List<(Uri Uri, Dictionary<string, string> Headers, byte[] Body)> Received = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var headers = request.Headers.Concat(request.Content!.Headers).ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
            Received.Add((request.RequestUri!, headers, await request.Content.ReadAsByteArrayAsync(ct)));
            return new HttpResponseMessage(answer(request));
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    [Fact]
    public async Task Queued_push_messages_are_encrypted_per_device_and_gone_devices_are_revoked()
    {
        var admin = await f.LoginAsync();
        var user = await TestData.CreateUserAsync(f, admin, "push", []);
        using var ua1 = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using var ua2 = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var auth1 = RandomNumberGenerator.GetBytes(16);
        var tag = TestData.Unique("dev").ToLowerInvariant();
        var live = $"https://fcm.googleapis.com/fcm/send/{tag}-live";
        var gone = $"https://fcm.googleapis.com/fcm/send/{tag}-gone";
        long tenantId;
        await using (var db = f.OpenDb())
        {
            tenantId = await db.ExecuteScalarAsync<long>("SELECT TenantId FROM core.AppUser WHERE Id = @Id", new { user.Id });
            foreach (var (endpoint, ua, auth) in new[] { (live, ua1, auth1), (gone, ua2, RandomNumberGenerator.GetBytes(16)) })
                await db.ExecuteAsync("""
                    INSERT core.PushSubscription(TenantId, UserId, Endpoint, EndpointHash, P256dh, Auth) VALUES (@tenantId, @uid, @endpoint, @hash, @key, @auth)
                    """, new
                {
                    tenantId, uid = user.Id, endpoint, hash = WebPushRules.EndpointHash(endpoint),
                    key = WebPushRules.ToBase64Url(WebPushCrypto.Uncompressed(ua.ExportParameters(false).Q)), auth = WebPushRules.ToBase64Url(auth),
                });
        }
        // the application queues the message through the notification service (same transaction as the business change in real use)
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("""
                INSERT core.OutboxMessage(TenantId, Channel, Recipient, Subject, Body) VALUES (@tenantId, N'PUSH', @r, N'Chờ phê duyệt', @body)
                """, new { tenantId, r = user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), body = "{\"title\":\"Chờ phê duyệt: " + tag + "\",\"url\":\"/approvals\"}" });

        var (pub, priv) = WebPushCrypto.GenerateVapidKeys();
        var options = new PushOptions { VapidPublicKey = pub, VapidPrivateKey = priv, Subject = "mailto:ops@example.invalid" };
        var service = new FakePushService(r => r.RequestUri!.AbsoluteUri.EndsWith("-live") ? HttpStatusCode.Created : HttpStatusCode.Gone);
        var dispatcher = new PushDispatcher(new DatabaseOptions { ConnectionString = f.RuntimeConnectionString }, options, new JobOptions(), new Factory(service),
            NullLogger<PushDispatcher>.Instance);
        using var key = WebPushCrypto.LoadVapidKey(options);
        while (await dispatcher.DispatchBatchAsync(key, CancellationToken.None) > 0) { }

        var mine = service.Received.Where(r => r.Uri.AbsoluteUri.Contains(tag)).ToList();
        Assert.Equal(2, mine.Count);
        var toLive = mine.Single(r => r.Uri.AbsoluteUri == live);
        Assert.Equal("aes128gcm", toLive.Headers["Content-Encoding"]);
        Assert.Equal("86400", toLive.Headers["TTL"]);
        Assert.StartsWith("vapid t=", toLive.Headers["Authorization"]);
        Assert.EndsWith($", k={pub}", toLive.Headers["Authorization"]);
        // the device can read it, and only it
        var body = toLive.Body;
        var asPublic = body[21..86];
        using var sender = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = asPublic[1..33], Y = asPublic[33..] } });
        var (cek, nonce) = WebPushCrypto.DeriveKeys(ua1.DeriveRawSecretAgreement(sender.PublicKey), auth1,
            WebPushCrypto.Uncompressed(ua1.ExportParameters(false).Q), asPublic, body[..16]);
        var plain = new byte[body.Length - 86 - 16];
        using (var gcm = new AesGcm(cek, 16)) gcm.Decrypt(nonce, body[86..^16], body[^16..], plain);
        Assert.Contains(tag, Encoding.UTF8.GetString(plain[..^1]));

        await using (var db = f.OpenDb())
        {
            var msg = await db.QuerySingleAsync<(string Status, int Attempts, string? LastError)>(
                "SELECT Status, Attempts, LastError FROM core.OutboxMessage WHERE Channel = N'PUSH' AND Body LIKE @p", new { p = "%" + tag + "%" });
            Assert.Equal(("SENT", 1), (msg.Status, msg.Attempts));
            var devices = (await db.QueryAsync<(string Endpoint, string? RevokeReason, DateTime? LastSuccessAt)>(
                "SELECT Endpoint, RevokeReason, LastSuccessAt FROM core.PushSubscription WHERE UserId = @Id", new { user.Id })).ToDictionary(d => d.Endpoint);
            Assert.Equal("EXPIRED", devices[gone].RevokeReason);
            Assert.Null(devices[live].RevokeReason);
            Assert.NotNull(devices[live].LastSuccessAt);
        }

        // a second message goes to the remaining device only; a user with no device left gets FAILED, not an endless retry
        await using (var db = f.OpenDb())
        {
            await db.ExecuteAsync("UPDATE core.PushSubscription SET RevokedAt = sysutcdatetime(), RevokeReason = N'USER' WHERE UserId = @Id", new { user.Id });
            await db.ExecuteAsync("INSERT core.OutboxMessage(TenantId, Channel, Recipient, Subject, Body) VALUES (@tenantId, N'PUSH', @r, N'x', N'{}')",
                new { tenantId, r = user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        }
        while (await dispatcher.DispatchBatchAsync(key, CancellationToken.None) > 0) { }
        await using (var db = f.OpenDb())
            Assert.Equal("FAILED", await db.ExecuteScalarAsync<string>(
                "SELECT TOP 1 Status FROM core.OutboxMessage WHERE Channel = N'PUSH' AND Recipient = @r ORDER BY Id DESC", new { r = user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) }));
    }
}
