using System.Net;

namespace SSR_Frameinator.Web.Access;

/// <summary>What counts as "the local network": addresses that can't come straight from the internet.</summary>
public static class LocalNetwork
{
    /// <summary>
    /// Private, loopback and link-local ranges, plus 100.64.0.0/10 (carrier-grade NAT, also used by Tailscale).
    /// Also the ranges trusted as reverse proxies (see Program.cs).
    /// </summary>
    public static IReadOnlyList<IPNetwork> Ranges { get; } =
    [
        IPNetwork.Parse("127.0.0.0/8"),
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.168.0.0/16"),
        IPNetwork.Parse("169.254.0.0/16"),
        IPNetwork.Parse("100.64.0.0/10"),
        IPNetwork.Parse("::1/128"),
        IPNetwork.Parse("fc00::/7"),
        IPNetwork.Parse("fe80::/10"),
    ];

    public static bool Contains(IPAddress? address)
    {
        if (address is null)
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return Ranges.Any(range => range.Contains(address));
    }
}
