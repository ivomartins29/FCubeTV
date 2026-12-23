using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace WPFWebApp.Services;

/// <summary>
/// Keeps addresses named by playlists, manifests and redirects from reaching this PC or the home network.
/// Only the server of the stream the viewer chose may be on it.
/// </summary>
public static class NetGuard
{
    private static readonly HttpRequestOptionsKey<string> Chosen = new("GameTime.ChosenServer");

    /// <summary>A handler that checks every connection it opens, redirects included.</summary>
    public static SocketsHttpHandler Handler() => new()
    {
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        // Through a proxy, where a request ends up couldn't be checked.
        UseProxy = false,
        ConnectCallback = ConnectAsync
    };

    /// <summary>Lets this request reach the server of <paramref name="stream"/>, wherever it is.</summary>
    public static void Allow(HttpRequestMessage message, string stream)
    {
        if (Uri.TryCreate(stream, UriKind.Absolute, out var uri))
            message.Options.Set(Chosen, $"{uri.IdnHost}:{uri.Port}");
    }

    private static async ValueTask<System.IO.Stream> ConnectAsync(
        SocketsHttpConnectionContext context, CancellationToken token)
    {
        var (host, port) = (context.DnsEndPoint.Host, context.DnsEndPoint.Port);
        var addresses = await Dns.GetHostAddressesAsync(host, token);
        if (!context.InitialRequestMessage.Options.TryGetValue(Chosen, out var chosen)
            || !chosen.Equals($"{host}:{port}", StringComparison.OrdinalIgnoreCase))
            addresses = addresses.Where(IsPublic).ToArray();
        if (addresses.Length == 0)
            throw new HttpRequestException($"Refused a local network address: {host}");

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, port, token);
            return new NetworkStream(socket, true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>False for this PC, the home network and other addresses that aren't on the internet.</summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address))
            return false;

        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return !(address.Equals(IPAddress.IPv6Any) || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal
                     || address.IsIPv6UniqueLocal || address.IsIPv6Multicast);

        return !(b[0] is 0 or 10 or 127 or >= 224
                 || b[0] == 100 && b[1] is >= 64 and <= 127
                 || b[0] == 169 && b[1] == 254
                 || b[0] == 172 && b[1] is >= 16 and <= 31
                 || b[0] == 192 && (b[1] == 168 || b[1] == 0 && b[2] == 0)
                 || b[0] == 198 && b[1] is 18 or 19);
    }
}
