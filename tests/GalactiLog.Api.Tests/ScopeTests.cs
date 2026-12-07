using System.Net;
using GalactiLog.Api.Services;
using GalactiLog.Api.Tests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GalactiLog.Api.Tests;

// Read keys and write keys. A failure here is a read key that changed something.
public class ScopeTests
{
    private const string Target = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";

    public static TheoryData<string, string> WriteRoutes => new()
    {
        { "POST", "/api/v1/scan" },
        { "PUT", $"/api/v1/targets/{Target}/notes" },
        { "PUT", $"/api/v1/targets/{Target}/sessions/2026-03-01/notes" },
    };

    [Theory]
    [MemberData(nameof(WriteRoutes))]
    public async Task AWriteRoute_WithAReadKey_Is403_AndNothingRuns(string method, string path)
    {
        await using var host = await ApiTestHost.StartAsync();

        var response = await host.SendJsonAsync(new HttpMethod(method), path, """{"notes":"x"}""", ApiTestHost.ReadKey);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("Write access required", await ApiTestHost.DetailAsync(response));
        Assert.False(response.Headers.Contains("WWW-Authenticate"));
        Assert.Equal(0, host.Scan.Requests);
    }

    [Theory]
    [MemberData(nameof(WriteRoutes))]
    public async Task AWriteRoute_WithAWriteKey_ReachesItsHandler(string method, string path)
    {
        var notes = new AcceptingNotesApi();
        await using var host = await ApiTestHost.StartAsync(configureServices: services => services.AddSingleton<INotesApi>(notes));

        var response = await host.SendJsonAsync(new HttpMethod(method), path, """{"notes":"x"}""", ApiTestHost.WriteKey);

        // The scan route answers 202 and the two notes routes 200. The notes service is a fake:
        // this host has no database, and NotesRouteTests runs the real one over one.
        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Accepted, HttpStatusCode.OK });
        Assert.Equal(method == "PUT" ? 1 : 0, notes.Calls);
    }

    [Fact]
    public async Task AWriteRoute_WithNoKey_Is401_Not403()
    {
        await using var host = await ApiTestHost.StartAsync();

        var response = await host.SendJsonAsync(HttpMethod.Post, "/api/v1/scan", "", key: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AReadRoute_WithAWriteKey_Works()
    {
        await using var host = await ApiTestHost.StartAsync();

        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync("/api/v1/scan/status", ApiTestHost.WriteKey)).StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/targets/x/point/nina")]
    [InlineData("/api/v1/targets/x/point/stellarium")]
    public async Task ThePointingRoutes_AreNotExposed(string path)
    {
        await using var host = await ApiTestHost.StartAsync();

        var response = await host.SendJsonAsync(HttpMethod.Post, path, "{}", ApiTestHost.WriteKey);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
