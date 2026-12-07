using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace GalactiLog.App.Services;

/// <summary>One IPv4 address this computer has right now, and the adapter it is on.</summary>
public sealed record LocalNetworkAddress(string Address, string AdapterName);

/// <summary>
/// The IPv4 addresses the local API could be reached on from another device: one per address
/// of every network adapter that is up, loopback and self-assigned (169.254.x.x) addresses left
/// out. Read each time it is asked, because a VPN or Wi-Fi adapter comes and goes.
/// </summary>
internal static class LocalNetworkAddresses
{
    public static IReadOnlyList<LocalNetworkAddress> Current()
    {
        try
        {
            return
            [
                .. NetworkInterface.GetAllNetworkInterfaces()
                    .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up
                        && adapter.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses
                        .Where(unicast => unicast.Address.AddressFamily == AddressFamily.InterNetwork
                            && !System.Net.IPAddress.IsLoopback(unicast.Address)
                            && !IsSelfAssigned(unicast.Address))
                        .Select(unicast => new LocalNetworkAddress(unicast.Address.ToString(), adapter.Name)))
                    .DistinctBy(entry => entry.Address)
                    .OrderBy(entry => entry.AdapterName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(entry => entry.Address, StringComparer.Ordinal),
            ];
        }
        catch (NetworkInformationException)
        {
            // The system would not list its adapters. "This PC only" is still offered.
            return [];
        }
    }

    private static bool IsSelfAssigned(System.Net.IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 169 && bytes[1] == 254;
    }
}
