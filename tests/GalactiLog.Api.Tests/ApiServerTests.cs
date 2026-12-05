using System.Net;
using System.Net.Sockets;
using GalactiLog.Api.Tests.TestSupport;
using GalactiLog.Core.Settings;
using Microsoft.Extensions.Logging;
using Xunit;

namespace GalactiLog.Api.Tests;

// The server's life: start, stop, restart, and every way a start can go wrong. A failure here
// is the application failing to open because another program holds a port.
public class ApiServerTests
{
    private static ApiServer Make(CapturingLoggerFactory? log = null)
        => new(ApiTestHost.Services(), log ?? new CapturingLoggerFactory());

    private static ApiServerOptions On(int port = 0, string? extra = null)
        => new() { Enabled = true, Port = port, ExtraBindAddress = extra };

    [Fact]
    public async Task ANewServer_IsStopped()
    {
        await using var server = Make();

        Assert.Equal(ApiServerState.Stopped, server.Status.State);
        Assert.Empty(server.Status.Endpoints);
    }

    [Fact]
    public async Task Start_ListensOnLoopbackOnly()
    {
        await using var server = Make();

        var status = await server.StartAsync(On());

        Assert.Equal(ApiServerState.Listening, status.State);
        Assert.Null(status.Message);
        Assert.StartsWith("http://127.0.0.1:", Assert.Single(status.Endpoints), StringComparison.Ordinal);
        Assert.Same(status, server.Status);
    }

    [Fact]
    public async Task Start_WithTheServerSwitchedOff_StaysStopped()
    {
        await using var server = Make();

        var status = await server.StartAsync(new ApiServerOptions { Enabled = false, Port = 0 });

        Assert.Equal(ApiServerState.Stopped, status.State);
    }

    [Fact]
    public async Task Stop_ClosesThePort_AndIsSafeToRepeat()
    {
        await using var server = Make();
        var endpoint = new Uri((await server.StartAsync(On())).Endpoints[0]);

        Assert.Equal(ApiServerState.Stopped, (await server.StopAsync()).State);
        Assert.Equal(ApiServerState.Stopped, (await server.StopAsync()).State);

        using var client = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => client.ConnectAsync(IPAddress.Loopback, endpoint.Port));
    }

    [Fact]
    public async Task APortAnotherProgramHolds_IsAFailedStatus_NotAnException()
    {
        using var squatter = new TcpListener(IPAddress.Loopback, 0);
        squatter.Start();
        var port = ((IPEndPoint)squatter.LocalEndpoint).Port;
        var log = new CapturingLoggerFactory();
        await using var server = Make(log);

        var status = await server.StartAsync(On(port));

        Assert.Equal(ApiServerState.Failed, status.State);
        Assert.Empty(status.Endpoints);
        Assert.Equal($"Port {port} is already in use by another program.", status.Message);
        Assert.Contains(log.Entries, entry => entry.Category == typeof(ApiServer).FullName && entry.Level == LogLevel.Warning);

        // A port in use is an everyday condition the status reports. It must not also arrive in
        // the application log as an error with a stack trace.
        Assert.DoesNotContain(log.Entries, entry => entry.Level >= LogLevel.Error);
    }

    [Fact]
    public async Task AfterAFailedStart_ApplyWithTheSameOptions_TriesAgain()
    {
        var squatter = new TcpListener(IPAddress.Loopback, 0);
        squatter.Start();
        var port = ((IPEndPoint)squatter.LocalEndpoint).Port;
        await using var server = Make();
        Assert.Equal(ApiServerState.Failed, (await server.StartAsync(On(port))).State);

        squatter.Stop();
        var status = await server.ApplyAsync(On(port));

        Assert.Equal(ApiServerState.Listening, status.State);
        Assert.Equal($"http://127.0.0.1:{port}", Assert.Single(status.Endpoints));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(65536)]
    public async Task APortThatIsNotAPort_IsAFailedStatus(int port)
    {
        await using var server = Make();

        var status = await server.StartAsync(On(port));

        Assert.Equal(ApiServerState.Failed, status.State);
        Assert.Contains(port.ToString(), status.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not an address")]
    [InlineData("my-desktop")]
    [InlineData("192.168.1")]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    public async Task AnExtraAddressThatCannotBeUsed_IsNeverWidened_TheServerListensOnLoopbackAndSaysSo(string extra)
    {
        await using var server = Make();

        var status = await server.StartAsync(On(extra: extra));

        Assert.Equal(ApiServerState.Listening, status.State);
        Assert.StartsWith("http://127.0.0.1:", Assert.Single(status.Endpoints), StringComparison.Ordinal);
        Assert.Contains("this computer only", status.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnExtraAddressThisMachineDoesNotHave_CostsOnlyThatAddress()
    {
        // 203.0.113.0/24 is reserved for documentation: no interface has it.
        var log = new CapturingLoggerFactory();
        await using var server = Make(log);

        var status = await server.StartAsync(On(extra: "203.0.113.7"));

        Assert.Equal(ApiServerState.Listening, status.State);
        Assert.StartsWith("http://127.0.0.1:", Assert.Single(status.Endpoints), StringComparison.Ordinal);
        Assert.Contains("203.0.113.7", status.Message, StringComparison.Ordinal);
        Assert.Contains(log.Entries, entry => entry.Category == typeof(ApiServer).FullName && entry.Level == LogLevel.Warning);

        using var client = new HttpClient { BaseAddress = new Uri(status.Endpoints[0]) };
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/scan/status")).StatusCode);
    }

    [Fact]
    public async Task LoopbackGivenAsTheExtraAddress_IsNotBoundTwice()
    {
        await using var server = Make();

        var status = await server.StartAsync(On(extra: "127.0.0.1"));

        Assert.Equal(ApiServerState.Listening, status.State);
        Assert.Null(status.Message);
        Assert.Single(status.Endpoints);
    }

    [Fact]
    public async Task Apply_WithUnchangedOptions_LeavesTheServerRunning()
    {
        await using var server = Make();
        var options = On();
        var first = await server.StartAsync(options);

        var second = await server.ApplyAsync(On());

        Assert.Same(first, second);
    }

    [Fact]
    public async Task Apply_WithChangedOptions_Restarts()
    {
        await using var server = Make();
        var first = await server.StartAsync(On());

        var second = await server.ApplyAsync(On() with { McpAllowScan = true });

        Assert.Equal(ApiServerState.Listening, second.State);
        Assert.NotSame(first, second);
    }

    [Fact]
    public async Task Apply_WithTheServerSwitchedOff_StopsIt()
    {
        await using var server = Make();
        await server.StartAsync(On());

        var status = await server.ApplyAsync(new ApiServerOptions { Enabled = false });

        Assert.Equal(ApiServerState.Stopped, status.State);
    }

    [Fact]
    public async Task StatusChanged_IsRaisedForEachChange_AndNotForANoOp()
    {
        await using var server = Make();
        var seen = new List<ApiServerState>();
        server.StatusChanged += (_, status) => seen.Add(status.State);

        await server.StartAsync(On());
        await server.ApplyAsync(On());
        await server.StopAsync();
        await server.StopAsync();

        Assert.Equal(new[] { ApiServerState.Listening, ApiServerState.Stopped }, seen);
    }

    [Fact]
    public async Task ASubscriberThatThrows_DoesNotBreakTheServer()
    {
        await using var server = Make();
        server.StatusChanged += (_, _) => throw new InvalidOperationException("the settings page is gone");

        var status = await server.StartAsync(On());

        Assert.Equal(ApiServerState.Listening, status.State);
    }

    [Fact]
    public async Task ConcurrentStarts_LeaveOneServer()
    {
        await using var server = Make();

        var statuses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => server.StartAsync(On())));

        Assert.All(statuses, status => Assert.Equal(ApiServerState.Listening, status.State));
        using var client = new HttpClient { BaseAddress = new Uri(server.Status.Endpoints[0]) };
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/scan/status")).StatusCode);
    }

    [Fact]
    public void Options_FromSettings_MapTheSixKeys()
    {
        var options = ApiServerOptions.FromSettings(new GeneralSettings
        {
            ApiEnabled = true,
            ApiPort = 9000,
            ApiBindAddress = " 100.64.0.7 ",
            ApiMcpEnabled = false,
            ApiMcpAllowNotes = true,
            ApiMcpAllowScan = true,
        });

        Assert.Equal(
            new ApiServerOptions
            {
                Enabled = true, Port = 9000, ExtraBindAddress = "100.64.0.7",
                McpEnabled = false, McpAllowNotes = true, McpAllowScan = true,
            },
            options);
    }

    [Fact]
    public void Options_FromDefaultSettings_AreOff_OnTheDefaultPort_LoopbackOnly_WithNoWriteTool()
    {
        var options = ApiServerOptions.FromSettings(new GeneralSettings());

        Assert.False(options.Enabled);
        Assert.Equal(8473, options.Port);
        Assert.Null(options.ExtraBindAddress);
        Assert.True(options.McpEnabled);
        Assert.False(options.McpAllowNotes);
        Assert.False(options.McpAllowScan);
        Assert.Equal(new ApiServerOptions(), options);
    }
}
