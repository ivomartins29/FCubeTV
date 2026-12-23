using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WPFWebApp.Services;

/// <param name="LocalAddress">This PC's address on the network the TV answered on.</param>
public sealed record CastDevice(string Name, IPAddress Address, int Port, IPAddress LocalAddress);

/// <summary>Finds TVs and speakers with Google Cast (Chromecast built-in) on the local network, over mDNS.</summary>
public static class CastDiscovery
{
    private static readonly IPEndPoint Multicast = new(IPAddress.Parse("224.0.0.251"), 5353);

    private static Task<IReadOnlyList<CastDevice>>? _search;

    /// <summary>What the last search found, so a menu can open without waiting for the next one.</summary>
    public static IReadOnlyList<CastDevice> Known { get; private set; } = Array.Empty<CastDevice>();

    /// <summary>Searches the network, or joins the search already under way.</summary>
    public static Task<IReadOnlyList<CastDevice>> FindAsync() =>
        _search is { IsCompleted: false } ? _search : _search = SearchAllAsync();

    private static async Task<IReadOnlyList<CastDevice>> SearchAllAsync()
    {
        var locals = NetworkInterface.GetAllNetworkInterfaces()
            .Where(network => network.OperationalStatus == OperationalStatus.Up
                              && network.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(network => network.GetIPProperties())
            .Where(properties => properties.GatewayAddresses.Count > 0)
            .SelectMany(properties => properties.UnicastAddresses)
            .Select(unicast => unicast.Address)
            .Where(address => address.AddressFamily == AddressFamily.InterNetwork);

        var found = await Task.WhenAll(locals.Select(SearchAsync));
        return Known = found.SelectMany(devices => devices).DistinctBy(device => device.Address)
            .OrderBy(device => device.Name).ToList();
    }

    private static async Task<List<CastDevice>> SearchAsync(IPAddress local)
    {
        var devices = new List<CastDevice>();
        try
        {
            using var udp = new UdpClient(new IPEndPoint(local, 0));
            var query = Query("_googlecast", "_tcp", "local");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await udp.SendAsync(query, Multicast, timeout.Token);
            await udp.SendAsync(query, Multicast, timeout.Token);

            while (true)
            {
                var reply = await udp.ReceiveAsync(timeout.Token);
                if (Parse(reply.Buffer) is var (name, port)
                    && devices.All(device => !device.Address.Equals(reply.RemoteEndPoint.Address)))
                {
                    devices.Add(new CastDevice(name, reply.RemoteEndPoint.Address, port, local));
                    // Others answer at about the same time, so there is no need to wait out the rest.
                    timeout.CancelAfter(TimeSpan.FromMilliseconds(700));
                }
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or SocketException)
        {
            // The search time is up, or this network doesn't allow it.
        }

        return devices;
    }

    // A question for the service's instances, asking for the answer to come straight back to us.
    private static byte[] Query(params string[] labels)
    {
        var packet = new List<byte> { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (var label in labels)
        {
            packet.Add((byte)label.Length);
            packet.AddRange(Encoding.ASCII.GetBytes(label));
        }

        packet.AddRange(new byte[] { 0, 0, 12, 0x80, 1 });
        return packet.ToArray();
    }

    /// <returns>The device's name and port, or null if the packet doesn't describe a Cast device.</returns>
    private static (string Name, int Port)? Parse(byte[] packet)
    {
        try
        {
            int Number(int at) => BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(at));

            int SkipName(int at)
            {
                while (packet[at] != 0)
                {
                    if ((packet[at] & 0xC0) == 0xC0)
                        return at + 2;
                    at += packet[at] + 1;
                }

                return at + 1;
            }

            var position = 12;
            for (var i = 0; i < Number(4); i++)
                position = SkipName(position) + 4;

            string? name = null;
            var port = 0;
            for (var i = 0; i < Number(6) + Number(8) + Number(10); i++)
            {
                position = SkipName(position);
                var type = Number(position);
                var length = Number(position + 8);
                var data = position + 10;
                position = data + length;

                if (type == 33) // SRV
                    port = Number(data + 4);
                else if (type == 16) // TXT
                {
                    for (var at = data; at < position; at += packet[at] + 1)
                    {
                        var entry = Encoding.UTF8.GetString(packet, at + 1, packet[at]);
                        if (entry.StartsWith("fn=", StringComparison.Ordinal))
                            name = entry[3..];
                    }
                }
            }

            return name != null && port > 0 ? (name, port) : null;
        }
        catch (Exception exception) when (exception is ArgumentException or IndexOutOfRangeException)
        {
            return null; // a cut-off or malformed packet
        }
    }
}
