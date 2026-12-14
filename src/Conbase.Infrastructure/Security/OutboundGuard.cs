using System.Net;
using System.Net.Sockets;
using Conbase.Application.Security;

namespace Conbase.Infrastructure.Security;

/// <summary>
/// SSRF defence at connect time: the address check runs after DNS resolution, so a public name that resolves – or is re-resolved
/// (DNS rebinding) – to loopback, private, link-local (cloud metadata), CGNAT, ULA or multicast space is refused. Redirects are not followed.
/// </summary>
public static class OutboundGuard
{
    public static SocketsHttpHandler Handler(OutboundOptions o) => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        ConnectCallback = async (ctx, ct) =>
        {
            var host = ctx.DnsEndPoint.Host;
            var allowAny = o.HostAllowed(host);
            var addresses = IPAddress.TryParse(host, out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host, ct);
            var target = addresses.FirstOrDefault(a => allowAny || !OutboundPolicy.IsBlocked(a))
                ?? throw new HttpRequestException("Địa chỉ đích bị chặn theo chính sách kết nối ra ngoài.");
            var socket = new Socket(target.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(target, ctx.DnsEndPoint.Port), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };
}
