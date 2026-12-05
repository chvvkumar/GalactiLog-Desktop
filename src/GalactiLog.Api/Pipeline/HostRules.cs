using System.Net;
using GalactiLog.Core.Settings;

namespace GalactiLog.Api.Pipeline;

// Which names a request may address the server by, and which pages may call it. Both rules are
// the defence against DNS rebinding: a page on another site can make a browser send requests to
// 127.0.0.1, but it cannot make them carry a loopback Host or Origin.
internal sealed class HostRules
{
    private readonly IPAddress? _extra;

    /// <param name="extraBindAddress">The one extra address the server is bound to, or null.</param>
    public HostRules(IPAddress? extraBindAddress) => _extra = Normalize(extraBindAddress);

    /// <summary>Whether a Host header's host part names this server: <c>localhost</c>, a
    /// loopback address or the extra bind address. The port is not part of the rule.</summary>
    public bool IsAllowedHost(string? host)
    {
        if (string.IsNullOrEmpty(host))
        {
            return false;
        }

        var bare = host.Length > 2 && host[0] == '[' && host[^1] == ']' ? host[1..^1] : host;
        // IpLiteral, not IPAddress.TryParse: the platform parser reads "2130706433" and "127.1" as
        // 127.0.0.1, and a Host header is no place to be generous.
        if (IpLiteral.TryParse(bare, out var parsed))
        {
            var address = Normalize(parsed)!;
            return IPAddress.IsLoopback(address) || address.Equals(_extra);
        }

        return string.Equals(bare, "localhost", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether an Origin header may call the server. No header at all is allowed, which
    /// is every client that is not a browser; one that is present must be an http or https origin
    /// whose host passes <see cref="IsAllowedHost"/>. The literal <c>null</c> a sandboxed page
    /// sends is refused.</summary>
    public bool IsAllowedOrigin(string? origin)
    {
        if (string.IsNullOrEmpty(origin))
        {
            return true;
        }

        return System.Uri.TryCreate(origin, UriKind.Absolute, out var parsed)
            && (parsed.Scheme == System.Uri.UriSchemeHttp || parsed.Scheme == System.Uri.UriSchemeHttps)
            && IsAllowedHost(parsed.Host);
    }

    private static IPAddress? Normalize(IPAddress? address)
        => address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address;
}
