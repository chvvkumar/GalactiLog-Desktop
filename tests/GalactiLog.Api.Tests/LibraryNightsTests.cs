using System.Net;
using System.Text.Json;
using Xunit;

namespace GalactiLog.Api.Tests;

// GET /api/v1/nights over a real library database. The host's clock stands at 2026-12-04, so the
// rolling year starts on 2025-12-04.
public class LibraryNightsTests
{
    private static async Task<LibraryTestHost> SeededAsync()
    {
        var host = await LibraryTestHost.StartAsync();
        var m31 = host.AddTarget("M 31");
        var m33 = host.AddTarget("M 33");

        // 2025: two nights, the second one day before the rolling window opens.
        host.AddFrames(2, m31.Id, new DateOnly(2025, 3, 1));
        host.AddFrames(1, m31.Id, new DateOnly(2025, 12, 3));

        // The first night inside the window: two targets, a frame that resolved to no target, and
        // a dark that is not a night's work.
        host.AddFrames(2, m31.Id, new DateOnly(2025, 12, 4));
        host.AddFrames(1, m33.Id, new DateOnly(2025, 12, 4), image => image.ExposureTime = 120.5);
        host.AddFrames(1, null, new DateOnly(2025, 12, 4));
        host.AddFrames(3, m31.Id, new DateOnly(2025, 12, 4), image => image.ImageType = "DARK");

        host.AddFrames(1, m33.Id, new DateOnly(2026, 6, 10));
        return host;
    }

    [Fact]
    public async Task WithAYear_ListsThatYearsNights_InDateOrder_WithTheWebsFourFields()
    {
        await using var host = await SeededAsync();

        var body = await host.BodyAsync("/api/v1/nights?year=2025");

        Assert.Equal(
            """[{"date":"2025-03-01","integration_seconds":600,"targets":1,"frames":2},""" +
            """{"date":"2025-12-03","integration_seconds":300,"targets":1,"frames":1},""" +
            """{"date":"2025-12-04","integration_seconds":1020.5,"targets":2,"frames":4}]""",
            body);
    }

    [Fact]
    public async Task WithNoYear_ListsTheLast365Days_NotEveryNight()
    {
        await using var host = await SeededAsync();

        var nights = await host.JsonAsync("/api/v1/nights");

        Assert.Equal(
            new[] { "2025-12-04", "2026-06-10" },
            nights.EnumerateArray().Select(night => night.GetProperty("date").GetString()));
    }

    [Fact]
    public async Task AYearOfZero_IsNoYear_AsOnTheWeb()
    {
        await using var host = await SeededAsync();

        var nights = await host.JsonAsync("/api/v1/nights?year=0");

        Assert.Equal(2, nights.GetArrayLength());
    }

    [Theory]
    [InlineData("1999")]
    [InlineData("-5")]
    [InlineData("10000")]
    [InlineData("2147483647")]
    public async Task AYearWithNoNights_IsAnEmptyList_NotARefusal(string year)
    {
        await using var host = await SeededAsync();

        Assert.Equal("[]", await host.BodyAsync($"/api/v1/nights?year={year}"));
    }

    [Fact]
    public async Task AnEmptyLibrary_IsAnEmptyList()
    {
        await using var host = await LibraryTestHost.StartAsync();

        Assert.Equal("[]", await host.BodyAsync("/api/v1/nights"));
        Assert.Equal("[]", await host.BodyAsync("/api/v1/nights?year=2026"));
    }

    [Fact]
    public async Task AYearThatIsNotANumber_Is422()
    {
        await using var host = await LibraryTestHost.StartAsync();

        var response = await host.GetAsync("/api/v1/nights?year=soon");

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("year must be an integer", document.RootElement.GetProperty("detail").GetString());
    }
}
