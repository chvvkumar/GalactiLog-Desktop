using System.Net;
using GalactiLog.Api.Pipeline;
using GalactiLog.Api.Tests.TestSupport;
using Xunit;

namespace GalactiLog.Api.Tests;

// The DNS rebinding defence: a request must be addressed to a name this server answers to, and a
// browser page from elsewhere may not call it. A failure here is a web page on another site
// driving the user's library through their own browser.
public class HostOriginTests
{
    private const string AnyRoute = "/api/v1/scan/status";

    [Theory]
    [InlineData("localhost")]
    [InlineData("LOCALHOST")]
    [InlineData("127.0.0.1")]
    [InlineData("[::1]")]
    [InlineData("::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("100.64.0.7")]
    public void AllowedHosts_AreLoopbackNamesAndTheBoundAddress(string host)
        => Assert.True(new HostRules(IPAddress.Parse("100.64.0.7")).IsAllowedHost(host));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("evil.example")]
    [InlineData("localhost.evil.example")]
    [InlineData("127.0.0.1.evil.example")]
    [InlineData("192.168.1.20")]
    [InlineData("100.64.0.8")]
    [InlineData("0.0.0.0")]
    [InlineData("my-desktop")]
    [InlineData("2130706433")]
    [InlineData("127.1")]
    [InlineData("0x7f.0.0.1")]
    public void OtherHosts_AreRefused(string? host)
        => Assert.False(new HostRules(IPAddress.Parse("100.64.0.7")).IsAllowedHost(host));

    [Fact]
    public void WithNoExtraAddress_OnlyLoopbackIsAllowed()
    {
        var rules = new HostRules(null);

        Assert.True(rules.IsAllowedHost("127.0.0.1"));
        Assert.False(rules.IsAllowedHost("100.64.0.7"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://localhost")]
    [InlineData("http://localhost:5173")]
    [InlineData("https://localhost")]
    [InlineData("http://127.0.0.1:8473")]
    [InlineData("http://[::1]:8473")]
    [InlineData("http://100.64.0.7:8473")]
    public void AllowedOrigins_AreNoneAtAll_LoopbackAndTheBoundAddress(string? origin)
        => Assert.True(new HostRules(IPAddress.Parse("100.64.0.7")).IsAllowedOrigin(origin));

    [Theory]
    [InlineData("null")]
    [InlineData("https://evil.example")]
    [InlineData("http://localhost.evil.example")]
    [InlineData("http://192.168.1.20")]
    [InlineData("file:///C:/page.html")]
    [InlineData("chrome-extension://abcdef")]
    [InlineData("localhost")]
    [InlineData("http://localhost, https://evil.example")]
    public void OtherOrigins_AreRefused(string origin)
        => Assert.False(new HostRules(IPAddress.Parse("100.64.0.7")).IsAllowedOrigin(origin));

    [Fact]
    public async Task ARequestWithNoOrigin_IsServed()
    {
        // Claude Code and every other non-browser client send none.
        await using var host = await ApiTestHost.StartAsync();

        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync(AnyRoute)).StatusCode);
    }

    [Theory]
    [InlineData("http://localhost:3000", HttpStatusCode.OK)]
    [InlineData("http://127.0.0.1", HttpStatusCode.OK)]
    [InlineData("https://evil.example", HttpStatusCode.Forbidden)]
    [InlineData("null", HttpStatusCode.Forbidden)]
    public async Task AnOriginHeader_MustBeLoopback(string origin, HttpStatusCode expected)
    {
        await using var host = await ApiTestHost.StartAsync();
        var request = host.Request(HttpMethod.Get, AnyRoute);
        request.Headers.TryAddWithoutValidation("Origin", origin);

        var response = await host.Client.SendAsync(request);

        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.Forbidden)
        {
            Assert.Equal("Origin not allowed", await ApiTestHost.DetailAsync(response));
        }
    }

    [Theory]
    [InlineData("localhost", HttpStatusCode.OK)]
    [InlineData("localhost:1", HttpStatusCode.OK)]
    [InlineData("evil.example", HttpStatusCode.Forbidden)]
    [InlineData("evil.example:8473", HttpStatusCode.Forbidden)]
    [InlineData("192.168.1.20", HttpStatusCode.Forbidden)]
    public async Task TheHostHeader_MustNameThisServer(string hostHeader, HttpStatusCode expected)
    {
        await using var host = await ApiTestHost.StartAsync();
        var request = host.Request(HttpMethod.Get, AnyRoute);
        request.Headers.Host = hostHeader;

        var response = await host.Client.SendAsync(request);

        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.Forbidden)
        {
            Assert.Equal("Host not allowed", await ApiTestHost.DetailAsync(response));
        }
    }

    [Fact]
    public async Task AForeignHost_IsRefusedBeforeItsKeyIsRead()
    {
        await using var host = await ApiTestHost.StartAsync();
        var request = host.Request(HttpMethod.Get, AnyRoute);
        request.Headers.Host = "evil.example";

        await host.Client.SendAsync(request);

        Assert.Equal(0, host.Keys.Lookups);
    }

    [Fact]
    public async Task NoCorsHeaderIsEverSent()
    {
        await using var host = await ApiTestHost.StartAsync();
        var request = host.Request(HttpMethod.Get, AnyRoute);
        request.Headers.TryAddWithoutValidation("Origin", "http://localhost:3000");

        var response = await host.Client.SendAsync(request);

        Assert.DoesNotContain(response.Headers, header => header.Key.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase));
    }
}
