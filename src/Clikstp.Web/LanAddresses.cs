using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Clikstp.Web;

/// <summary>
/// This computer's addresses a phone on the same network could open the page at: IPv4, on adapters that are up and
/// have a default gateway (the home network). Virtual ones without one (Hyper-V, WSL, VirtualBox) are left out, since a
/// phone can't reach them.
/// </summary>
public static class LanAddresses
{
    public static IReadOnlyList<string> List()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                    && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Select(n => (Props: n.GetIPProperties(), n))
                .Select(x => (Gateway: x.Props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork
                        && !g.Address.Equals(IPAddress.Any)),
                    Addresses: x.Props.UnicastAddresses.Select(u => u.Address)
                        .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a) && !IsLinkLocal(a))))
                .Where(x => x.Gateway)
                .SelectMany(x => x.Addresses)
                .Select(a => a.ToString())
                .Distinct()
                .ToList();
        }
        catch (NetworkInformationException)
        {
            return Array.Empty<string>();
        }
    }

    // 169.254.x.x: an adapter that got no address from the network.
    private static bool IsLinkLocal(IPAddress a) => a.GetAddressBytes() is [169, 254, ..];
}
