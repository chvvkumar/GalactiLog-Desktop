using System.Net;
using GalactiLog.Api.Services;
using GalactiLog.Api.Tests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace GalactiLog.Api.Tests;

// Every refusal and every failure is {"detail": "..."} and nothing else. A failure here is a
// client that parses the web API's errors and cannot parse the desktop's.
public class ErrorEnvelopeTests
{
    [Fact]
    public async Task AnUnknownPath_Is404NotFound()
    {
        await using var host = await ApiTestHost.StartAsync();

        var response = await host.GetAsync("/api/v1/no-such-route");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("Not Found", await ApiTestHost.DetailAsync(response));
    }

    [Fact]
    public async Task AWrongMethod_Is405MethodNotAllowed()
    {
        await using var host = await ApiTestHost.StartAsync();

        var response = await host.SendJsonAsync(HttpMethod.Delete, "/api/v1/scan/status", "", ApiTestHost.WriteKey);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal("Method Not Allowed", await ApiTestHost.DetailAsync(response));
    }

    [Fact]
    public async Task AnUnhandledError_Is500_SaysNothingOfTheCause_AndIsLoggedOnce()
    {
        var targets = new FakeTargetsApi { Throw = new InvalidOperationException("SQLite Error 14: unable to open C:\\Users\\someone\\galactilog.db") };
        await using var host = await ApiTestHost.StartAsync(configureServices: services => services.AddSingleton<ITargetsApi>(targets));

        var response = await host.GetAsync("/api/v1/targets?page=2");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("Internal server error", await ApiTestHost.DetailAsync(response));

        var logged = Assert.Single(host.Log.Entries, entry => entry.Level == LogLevel.Error);
        Assert.IsType<InvalidOperationException>(logged.Exception);
        Assert.Contains("/api/v1/targets", logged.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("page=2", logged.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARefusalThrownByAService_KeepsItsStatusAndText_AndIsNotLoggedAsAnError()
    {
        var targets = new FakeTargetsApi { Throw = ApiException.NotFound("Target has been merged") };
        await using var host = await ApiTestHost.StartAsync(configureServices: services => services.AddSingleton<ITargetsApi>(targets));

        var response = await host.GetAsync("/api/v1/targets");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("Target has been merged", await ApiTestHost.DetailAsync(response));
        Assert.DoesNotContain(host.Log.Entries, entry => entry.Level >= LogLevel.Error);
    }

    [Fact]
    public async Task ABodyOverTheLimit_Is413()
    {
        await using var host = await ApiTestHost.StartAsync();
        var body = "{\"notes\":\"" + new string('x', (int)ApiLimits.MaxRequestBodyBytes + 1) + "\"}";

        var response = await host.SendJsonAsync(
            HttpMethod.Put, "/api/v1/targets/3f2504e0-4f89-41d3-9a0c-0305e82c3301/notes", body, ApiTestHost.WriteKey);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task TheServerHeader_IsNotSent()
    {
        await using var host = await ApiTestHost.StartAsync();

        var response = await host.GetAsync("/api/v1/scan/status");

        Assert.False(response.Headers.Contains("Server"));
    }

    [Fact]
    public async Task ASuccessfulRequest_LogsNothingAtInformationFromTheFramework()
    {
        await using var host = await ApiTestHost.StartAsync();

        await host.GetAsync("/api/v1/scan/status");

        Assert.DoesNotContain(
            host.Log.Entries,
            entry => entry.Level < LogLevel.Warning && entry.Category.StartsWith("Microsoft.", StringComparison.Ordinal));
    }
}
