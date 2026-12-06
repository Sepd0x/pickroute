using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace SRT.Core;

/// <summary>
/// For a link someone else wrote (an own Discord image): the app asks only an address on the internet, never this PC, the home
/// network or the phone's. A name says nothing about where it leads ("127.0.0.1.nip.io" is this PC, and a name can answer with one
/// address when it is checked and another when it is asked), so the check is made on the address itself, at the moment of connecting,
/// and the connection goes to that same address (<see cref="Handler"/>).
/// </summary>
public static class PublicHosts
{
    /// <summary>
    /// An address on the internet. Not: this PC (127.0.0.0/8, ::1), "this network" (0.0.0.0/8, ::), private networks (10.0.0.0/8,
    /// 172.16.0.0/12, 192.168.0.0/16, fc00::/7, fec0::/10), link-local (169.254.0.0/16, fe80::/10), carriers' shared space
    /// (100.64.0.0/10), the test block 198.18.0.0/15, multicast and reserved (224.0.0.0/3, ff00::/8), nor an
    /// IPv6 address that carries one of those inside (IPv4-mapped, IPv4-compatible, NAT64 64:ff9b::/96, 6to4 2002::/16).
    /// </summary>
    public static bool IsPublic(IPAddress ip)
    {
        if (ip == null) return false;
        if (ip.AddressFamily == AddressFamily.InterNetwork) return IsPublicV4(ip.GetAddressBytes());
        if (ip.AddressFamily != AddressFamily.InterNetworkV6) return false;
        var b = ip.GetAddressBytes();
        if (ip.IsIPv4MappedToIPv6) return IsPublicV4(b[12..]);
        if (b[..12].All(x => x == 0)) return false;   // ::, ::1 and the old IPv4-compatible ::a.b.c.d
        if ((b[0] & 0xFE) == 0xFC) return false;   // fc00::/7, unique local
        if (b[0] == 0xFE && (b[1] & 0x80) == 0x80) return false;   // fe80::/10 link-local and fec0::/10 site-local
        if (b[0] == 0xFF) return false;   // multicast
        if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B && b[4..12].All(x => x == 0)) return IsPublicV4(b[12..]);   // NAT64
        if (b[0] == 0x20 && b[1] == 0x02) return IsPublicV4(b[2..6]);   // 6to4
        return true;
    }

    static bool IsPublicV4(byte[] b) =>
        b.Length == 4 && !(b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224
            || b[0] == 100 && (b[1] & 0xC0) == 64
            || b[0] == 169 && b[1] == 254
            || b[0] == 172 && (b[1] & 0xF0) == 16
            || b[0] == 192 && b[1] == 168
            || b[0] == 198 && (b[1] & 0xFE) == 18);

    /// <summary>
    /// The addresses <paramref name="host"/> may be reached at: all it resolves to, and only if every one is on the internet
    /// (<see cref="IsPublic"/>). One address of this PC or of a private network among them and none is used.
    /// </summary>
    /// <exception cref="HttpRequestException">The name has no address, or one that isn't on the internet.</exception>
    public static async Task<IPAddress[]> Resolve(string host, Func<string, CancellationToken, Task<IPAddress[]>> resolver = null,
        Func<IPAddress, bool> allowed = null, CancellationToken ct = default)
    {
        allowed ??= IsPublic;
        IPAddress[] all;
        if (IPAddress.TryParse(host, out var literal)) all = [literal];
        else
        {
            try { all = await (resolver != null ? resolver(host, ct) : Dns.GetHostAddressesAsync(host, ct)).ConfigureAwait(false); }
            catch (SocketException ex) { throw new HttpRequestException("the name has no address (" + ex.SocketErrorCode + ")", ex); }
        }
        if (all == null || all.Length == 0) throw new HttpRequestException("the name has no address");
        if (!all.All(allowed)) throw new HttpRequestException("the link leads to this PC or a private network");
        return all;
    }

    /// <summary>
    /// A handler that connects only to addresses on the internet: each connection resolves the name itself, refuses it unless every
    /// address is public, and connects to an address it checked (never resolved a second time). No redirects followed, and no proxy:
    /// through a proxy the address asked for would be the proxy's, and the check would say nothing.
    /// </summary>
    /// <param name="resolver">For the tests: a name's addresses without the network.</param>
    /// <param name="allowed">For the tests: which addresses count as allowed.</param>
    public static SocketsHttpHandler Handler(Func<string, CancellationToken, Task<IPAddress[]>> resolver = null, Func<IPAddress, bool> allowed = null) => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        ConnectCallback = async (context, ct) =>
        {
            var addresses = await Resolve(context.DnsEndPoint.Host, resolver, allowed, ct).ConfigureAwait(false);
            Exception last = null;
            foreach (var ip in addresses)
            {
                var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(ip, context.DnsEndPoint.Port), ct).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch (Exception ex) when (ex is SocketException or OperationCanceledException)
                {
                    socket.Dispose();
                    if (ex is OperationCanceledException) throw;
                    last = ex;
                }
            }
            throw new HttpRequestException("couldn't connect", last);
        },
    };
}
