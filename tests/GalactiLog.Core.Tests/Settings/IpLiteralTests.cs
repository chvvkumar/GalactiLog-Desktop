using System.Net;
using GalactiLog.Core.Settings;
using Xunit;

namespace GalactiLog.Core.Tests.Settings;

// The address the local API binds beside loopback is typed by a person. A failure here is a typo
// that the platform's lenient parser turns into some other address, which the server then binds.
public class IpLiteralTests
{
    [Theory]
    [InlineData("192.168.1.20")]
    [InlineData(" 100.64.0.7 ")]
    [InlineData("127.0.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("::1")]
    [InlineData("fd7a:115c:a1e0::1")]
    public void AWrittenAddress_Parses(string text)
    {
        Assert.True(IpLiteral.TryParse(text, out var address));
        Assert.Equal(IPAddress.Parse(text.Trim()), address);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("192.168.1")]
    [InlineData("2130706433")]
    [InlineData("1")]
    [InlineData("0x7f.0.0.1")]
    [InlineData("192.168.001.020")]
    [InlineData("192.168.1.20:8473")]
    [InlineData("my-desktop")]
    [InlineData("localhost")]
    public void AnythingElse_DoesNot(string? text)
    {
        Assert.False(IpLiteral.TryParse(text, out var address));
        Assert.Null(address);
    }

    [Theory]
    [InlineData("0.0.0.0", true)]
    [InlineData("::", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("192.168.1.20", false)]
    public void IsUnspecified_NamesTheTwoWildcards(string text, bool expected)
        => Assert.Equal(expected, IpLiteral.IsUnspecified(IPAddress.Parse(text)));
}
