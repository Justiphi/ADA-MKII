using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ADA_MKII_API.Web;

/// <summary>
/// Connections that can only reach the public internet.
///
/// ADA-MKII-Server runs beside the database, on somebody's home network or a VPS,
/// and is asked to open addresses that strangers wrote. The check is made on the
/// address actually being connected to, at the moment of connecting, so neither a
/// redirect nor a name that resolves differently the second time gets round it.
/// </summary>
public static class PublicInternet
{
    /// <summary>
    /// Everything not on the open internet, from the IANA special-purpose registry.
    /// 100.64.0.0/10 matters most here after the home ranges: it is where Tailscale
    /// puts the user's own devices.
    /// </summary>
    private static readonly IPNetwork[] Reserved =
    [
        .. new[]
        {
            "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12",
            "192.0.0.0/24", "192.0.2.0/24", "192.31.196.0/24", "192.52.193.0/24", "192.88.99.0/24",
            "192.168.0.0/16", "192.175.48.0/24", "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24",
            "224.0.0.0/3",
        }.Select(IPNetwork.Parse),
    ];

    /// <summary>
    /// IPv4 only. A device at home usually has a public IPv6 address with nothing
    /// about it to say that it is at home, so IPv6 cannot be judged this way.
    /// </summary>
    public static bool Contains(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        return address.AddressFamily == AddressFamily.InterNetwork && !Array.Exists(Reserved, r => r.Contains(address));
    }

    public static SocketsHttpHandler CreateHandler() => new()
    {
        ConnectCallback = ConnectAsync,

        // A proxy would make the connection for us, unchecked.
        UseProxy = false,

        // Followed by hand, so that each address is checked in turn.
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        MaxResponseHeadersLength = 64,
    };

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, AddressFamily.InterNetwork, cancellationToken);

        // All of them, not any: a name with one address at home is up to something.
        if (addresses.Length == 0 || !Array.TrueForAll(addresses, a => Contains(a) && !IsThisMachine(a)))
        {
            throw new NotPublicException();
        }

        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };

        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>A VPS holds its public address itself, and services there may trust callers that come from it.</summary>
    private static bool IsThisMachine(IPAddress address) =>
        Array.Exists(
            NetworkInterface.GetAllNetworkInterfaces(),
            i => i.GetIPProperties().UnicastAddresses.Any(u => u.Address.Equals(address)));
}

/// <summary>The address is not on the public internet.</summary>
public sealed class NotPublicException : IOException
{
    public NotPublicException()
        : base("That address is not on the public internet.")
    {
    }

    public NotPublicException(string message)
        : base(message)
    {
    }

    public NotPublicException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
