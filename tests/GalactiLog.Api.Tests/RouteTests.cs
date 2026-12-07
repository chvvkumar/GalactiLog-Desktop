using System.Net;
using System.Text.Json;
using GalactiLog.Api.Services;
using GalactiLog.Api.Tests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GalactiLog.Api.Tests;

// The web application's parameters, defaults, caps and status codes, checked on the targets
// routes with a fake service behind them. A failure here is a client written against the web
// API getting a different answer from the desktop for the same request.
public class RouteTests
{
    private static readonly string Known = FakeTargetsApi.Known.ToString();

    private static async Task<(ApiTestHost Host, FakeTargetsApi Targets)> StartAsync()
    {
        var targets = new FakeTargetsApi();
        var host = await ApiTestHost.StartAsync(configureServices: services => services.AddSingleton<ITargetsApi>(targets));
        return (host, targets);
    }

    [Fact]
    public async Task ListTargets_DefaultsToPage1Of50_ByIntegrationDescending()
    {
        var (host, targets) = await StartAsync();
        await using var _ = host;

        var response = await host.GetAsync("/api/v1/targets");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new TargetListQuery(1, 50, TargetSort.Integration, true), Assert.Single(targets.Calls)[1]);
    }

    [Fact]
    public async Task ListTargets_PassesTheWebsFourParameters()
    {
        var (host, targets) = await StartAsync();
        await using var _ = host;

        var response = await host.GetAsync("/api/v1/targets?page=3&page_size=200&sort_by=lastSession&sort_dir=asc");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new TargetListQuery(3, 200, TargetSort.LastSession, false), Assert.Single(targets.Calls)[1]);
    }

    [Theory]
    [InlineData("date_from=2026-03-01&date_to=2026-03-14", "2026-03-01", "2026-03-14")]
    [InlineData("date_from=2026-03-01&date_to=", "2026-03-01", null)]
    // Crossed ends are passed down, as the web passes them: they select nothing.
    [InlineData("date_from=2026-03-14&date_to=2026-03-01", "2026-03-14", "2026-03-01")]
    public async Task ListTargets_PassesTheWebsNightWindow(string query, string? from, string? to)
    {
        var (host, targets) = await StartAsync();
        await using var _ = host;

        var response = await host.GetAsync($"/api/v1/targets?{query}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var nights = new NightRange(
            from is null ? null : DateOnly.ParseExact(from, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            to is null ? null : DateOnly.ParseExact(to, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(new TargetListQuery(1, 50, TargetSort.Integration, true, nights), Assert.Single(targets.Calls)[1]);
    }

    [Theory]
    [InlineData("/api/v1/targets?page=0")]
    [InlineData("/api/v1/targets?page=abc")]
    [InlineData("/api/v1/targets?page_size=0")]
    [InlineData("/api/v1/targets?page_size=201")]
    [InlineData("/api/v1/targets?sort_by=lastsession")]
    [InlineData("/api/v1/targets?sort_by=id")]
    [InlineData("/api/v1/targets?sort_dir=down")]
    [InlineData("/api/v1/targets/not-a-uuid")]
    [InlineData("/api/v1/targets/obj:Some%20Name")]
    [InlineData("/api/v1/targets/{0}/frames?page_size=1001")]
    [InlineData("/api/v1/targets/{0}/frames?page=0")]
    [InlineData("/api/v1/search")]
    [InlineData("/api/v1/search?q=")]
    [InlineData("/api/v1/search?q=m31&limit=51")]
    [InlineData("/api/v1/search?q=m31&limit=0")]
    [InlineData("/api/v1/nights?year=soon")]
    [InlineData("/api/v1/mosaics/not-a-uuid")]
    public async Task AParameterOutOfRange_Is422_AndTheServiceIsNotCalled(string path)
    {
        var (host, targets) = await StartAsync();
        await using var _ = host;

        var response = await host.GetAsync(string.Format(path, Known));

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        Assert.False(string.IsNullOrEmpty(await ApiTestHost.DetailAsync(response)));
        Assert.Empty(targets.Calls);
    }

    [Theory]
    [InlineData("2026-13-01")]
    [InlineData("2026-3-1")]
    [InlineData("yesterday")]
    [InlineData("20260301")]
    public async Task ABadSessionDate_Is400_WithTheWebsText(string date)
    {
        var (host, targets) = await StartAsync();
        await using var _ = host;

        var response = await host.GetAsync($"/api/v1/targets/{Known}/sessions/{date}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("date must be YYYY-MM-DD", await ApiTestHost.DetailAsync(response));
        Assert.Empty(targets.Calls);
    }

    [Fact]
    public async Task ABadSessionDate_OnTheNotesRoute_Is400Too()
    {
        var (host, _) = await StartAsync();
        await using var __ = host;

        var response = await host.SendJsonAsync(
            HttpMethod.Put, $"/api/v1/targets/{Known}/sessions/not-a-date/notes", """{"notes":"x"}""", ApiTestHost.WriteKey);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("date must be YYYY-MM-DD", await ApiTestHost.DetailAsync(response));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/sessions")]
    [InlineData("/sessions/2026-03-01")]
    [InlineData("/frames")]
    [InlineData("/export")]
    [InlineData("/thumbnail")]
    public async Task AnUnknownTarget_Is404TargetNotFound(string suffix)
    {
        var (host, _) = await StartAsync();
        await using var __ = host;

        var response = await host.GetAsync($"/api/v1/targets/{Guid.NewGuid()}{suffix}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("Target not found", await ApiTestHost.DetailAsync(response));
    }

    [Fact]
    public async Task Session_PassesTheParsedDate()
    {
        var (host, targets) = await StartAsync();
        await using var _ = host;

        var response = await host.GetAsync($"/api/v1/targets/{Known}/sessions/2026-03-01");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new DateOnly(2026, 3, 1), Assert.Single(targets.Calls)[2]);
    }

    [Fact]
    public async Task Frames_DefaultToPage1Of200_AndAcceptUpTo1000()
    {
        var (host, targets) = await StartAsync();
        await using var _ = host;

        await host.GetAsync($"/api/v1/targets/{Known}/frames");
        await host.GetAsync($"/api/v1/targets/{Known}/frames?page=2&page_size=1000");

        Assert.Equal(new object?[] { 1, 200 }, targets.Calls[0][2..]);
        Assert.Equal(new object?[] { 2, 1000 }, targets.Calls[1][2..]);
    }

    [Fact]
    public async Task Export_PassesNullForAllNights_AndTheListedNightsOtherwise()
    {
        var (host, targets) = await StartAsync();
        await using var _ = host;

        await host.GetAsync($"/api/v1/targets/{Known}/export");
        await host.GetAsync($"/api/v1/targets/{Known}/export?sessions=2026-03-01,%202026-03-02,nonsense");

        Assert.Null(targets.Calls[0][2]);
        Assert.Equal(
            new[] { new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 2) },
            Assert.IsAssignableFrom<IReadOnlyList<DateOnly>>(targets.Calls[1][2]));
    }

    [Fact]
    public async Task Search_DefaultsToTen_AndPassesTheQuery()
    {
        var (host, targets) = await StartAsync();
        await using var _ = host;

        var response = await host.GetAsync("/api/v1/search?q=north%20america");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new object?[] { "search", "north america", 10 }, Assert.Single(targets.Calls));
    }

    [Fact]
    public async Task Thumbnail_IsServedAsJpegBytes()
    {
        var (host, _) = await StartAsync();
        await using var __ = host;

        var response = await host.GetAsync($"/api/v1/targets/{Known}/thumbnail");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }, await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task AResponse_IsSnakeCaseJson_WithNullsWritten_AndDictionaryKeysLeftAlone()
    {
        var (host, _) = await StartAsync();
        await using var __ = host;

        var response = await host.GetAsync("/api/v1/targets");
        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        var item = document.RootElement.GetProperty("items")[0];

        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(50, document.RootElement.GetProperty("page_size").GetInt32());
        Assert.Equal(3600, item.GetProperty("total_integration_seconds").GetDouble());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("catalog_id").ValueKind);
        Assert.Equal(JsonValueKind.Null, item.GetProperty("position").GetProperty("ra").ValueKind);
        Assert.Equal(1800, item.GetProperty("filter_totals").GetProperty("Hα").GetDouble());
        Assert.True(item.GetProperty("filter_totals").TryGetProperty("OIII", out _));

        // Written as text, not as a \u escape.
        Assert.Contains("Hα", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"notes": 5}""")]
    public async Task ANotesBodyThatDoesNotFit_Is422(string body)
    {
        await using var host = await ApiTestHost.StartAsync();

        var response = await host.SendJsonAsync(HttpMethod.Put, $"/api/v1/targets/{Known}/notes", body, ApiTestHost.WriteKey);

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
    }

    [Fact]
    public async Task ANotesBodyThatIsNotJson_Is422()
    {
        await using var host = await ApiTestHost.StartAsync();
        var request = host.Request(HttpMethod.Put, $"/api/v1/targets/{Known}/notes", ApiTestHost.WriteKey);
        request.Content = new StringContent("notes=x", System.Text.Encoding.UTF8, "application/x-www-form-urlencoded");

        var response = await host.Client.SendAsync(request);

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
    }
}
