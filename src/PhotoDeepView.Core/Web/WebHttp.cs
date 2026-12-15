using System.Net;
using System.Net.Sockets;

namespace PhotoDeepView.Core.Web;

/// <summary>
/// Client HTTP de l'indexation des sites web. Il s'identifie (« PhotoDeepView/… ») et ne se connecte qu'à des adresses
/// publiques d'Internet : une page ou une redirection ne peut pas lui faire contacter un appareil du réseau local
/// (box, NAS, imprimante…) ni l'ordinateur lui-même. Seul le site donné par l'utilisateur peut être sur le réseau local.
/// </summary>
public static class WebHttp
{
    public static string UserAgent { get; } =
        $"{RobotsTxt.AgentToken}/{typeof(WebHttp).Assembly.GetName().Version?.ToString(3) ?? "2.0"} (+https://github.com/grmic/photodeepview)";

    public static HttpClient Create(string siteHost, TimeSpan timeout)
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = true,
            UseProxy = false, // chaque connexion est vérifiée ci-dessous ; un proxy masquerait la vraie destination
            MaxAutomaticRedirections = 5,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectCallback = async (context, cancellationToken) =>
            {
                var host = context.DnsEndPoint.Host;
                var addresses = IPAddress.TryParse(host, out var literal)
                    ? [literal]
                    : await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
                var allowLocal = string.Equals(host, siteHost, StringComparison.OrdinalIgnoreCase);
                var usable = addresses.Where(a => allowLocal || IsPublic(a)).ToArray();
                if (usable.Length == 0)
                {
                    throw new HttpRequestException(Localization.L.F("Adresse refusée (réseau local) : {0}", host));
                }
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(usable, context.DnsEndPoint.Port, cancellationToken).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        };
        var client = new HttpClient(handler) { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        return client;
    }

    /// <summary>Adresse publique d'Internet (ni l'ordinateur, ni le réseau local, ni une plage réservée).</summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return false;
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return !(b[0] == 0 || b[0] == 10 || b[0] == 127
                     || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)   // CGNAT
                     || (b[0] == 169 && b[1] == 254)                 // lien local
                     || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                     || (b[0] == 192 && b[1] == 168)
                     || (b[0] == 192 && b[1] == 0 && b[2] == 0)
                     || (b[0] == 198 && (b[1] == 18 || b[1] == 19))
                     || b[0] >= 224);                                // multidiffusion et réservées
        }
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast || address.Equals(IPAddress.IPv6None)) return false;
            var b = address.GetAddressBytes();
            if ((b[0] & 0xFE) == 0xFC) return false; // adresses locales uniques fc00::/7
            return true;
        }
        return false;
    }
}
