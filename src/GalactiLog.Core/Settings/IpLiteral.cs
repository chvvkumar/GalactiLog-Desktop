using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;

namespace GalactiLog.Core.Settings;

/// <summary>
/// Reads an IP address the way a person writes one. <see cref="IPAddress.TryParse(string, out IPAddress)"/>
/// alone is too generous for a setting or a Host header: it reads <c>192.168.1</c> as
/// 192.168.0.1 and <c>2130706433</c> as 127.0.0.1, so a typo would bind an address nobody
/// typed. An IPv4 address here is four dotted decimal numbers and nothing else; an IPv6
/// address is whatever the platform accepts.
/// </summary>
public static class IpLiteral
{
    public static bool TryParse(string? text, [NotNullWhen(true)] out IPAddress? address)
    {
        address = null;
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed) || !IPAddress.TryParse(trimmed, out var parsed))
        {
            return false;
        }

        if (parsed.AddressFamily == AddressFamily.InterNetwork && !string.Equals(parsed.ToString(), trimmed, StringComparison.Ordinal))
        {
            return false;
        }

        address = parsed;
        return true;
    }

    /// <summary>Whether the address means "every interface": 0.0.0.0 or ::.</summary>
    public static bool IsUnspecified(IPAddress address)
        => address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any);
}
