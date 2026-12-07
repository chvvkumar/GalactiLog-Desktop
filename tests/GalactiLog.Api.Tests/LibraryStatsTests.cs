using System.Text.Json;
using GalactiLog.Core.Settings;
using GalactiLog.Data.Tests;
using Xunit;

namespace GalactiLog.Api.Tests;

// GET /api/v1/stats over a real library database: the web's slim overview, built from the
// Statistics page's own query.
public class LibraryStatsTests
{
    private static readonly DateOnly First = new(2026, 3, 1);
    private static readonly DateOnly Second = new(2026, 3, 2);

    private static async Task<LibraryTestHost> SeededAsync()
    {
        var host = await LibraryTestHost.StartAsync();
        var m31 = host.AddTarget("M 31");
        var ngc = host.AddTarget("NGC 7000");

        host.AddFrames(3, m31.Id, First, image => (image.FilterUsed, image.Telescope, image.Camera) = ("Ha", "RC8", "ASI2600MM"));
        host.AddFrames(1, ngc.Id, Second, image => (image.FilterUsed, image.Telescope, image.Camera) = ("OIII", "RC8", "ASI2600MM"));

        // Two frames whose OBJECT never resolved: an obj: group on the dashboard, no target row.
        host.AddFrames(2, null, Second, image =>
        {
            (image.FilterUsed, image.Telescope) = ("Ha", "FRA600");
            image.RawHeaders = LibrarySeeder.RawHeadersWithObject("Mystery Blob");
        });

        host.AddFrames(1, m31.Id, new DateOnly(2026, 3, 5), image => (image.ImageType, image.FilterUsed, image.Camera) = ("DARK", "Ha", "ASI2600MM"));
        return host;
    }

    [Fact]
    public async Task AnEmptyLibrary_AnswersZeroes_EmptyLists_AndNoSite()
    {
        await using var host = await LibraryTestHost.StartAsync();

        Assert.Equal(
            """{"totals":{"targets":0,"frames":0,"integration_seconds":0,"nights":0},"top_targets":[],"filter_usage":{},"cameras":[],"telescopes":[],"site":null}""",
            await host.BodyAsync("/api/v1/stats"));
    }

    [Fact]
    public async Task Totals_CountLightFramesOnly_AndNightsAreDistinctSessionDates()
    {
        await using var host = await SeededAsync();

        var totals = (await host.JsonAsync("/api/v1/stats")).GetProperty("totals");

        Assert.Equal(["targets", "frames", "integration_seconds", "nights"], JsonAssert.Names(totals));
        Assert.Equal(2, totals.GetProperty("targets").GetInt32());
        Assert.Equal(6, totals.GetProperty("frames").GetInt32());
        Assert.Equal(1800, totals.GetProperty("integration_seconds").GetDouble());
        Assert.Equal(2, totals.GetProperty("nights").GetInt32());
    }

    [Fact]
    public async Task TopTargets_AreResolvedTargetsByIntegration_AndAnUnresolvedNameIsNotAmongThem()
    {
        await using var host = await SeededAsync();

        var body = await host.BodyAsync("/api/v1/stats");
        using var document = JsonDocument.Parse(body);
        var top = document.RootElement.GetProperty("top_targets");

        Assert.Equal(
            """[{"name":"M 31","integration_seconds":900},{"name":"NGC 7000","integration_seconds":300}]""",
            top.GetRawText());
        Assert.DoesNotContain("obj:", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Mystery", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FilterUsageAndEquipment_AreByName_MostUsedFirst()
    {
        await using var host = await SeededAsync();

        var stats = await host.JsonAsync("/api/v1/stats");

        Assert.Equal("""{"Ha":1500,"OIII":300}""", stats.GetProperty("filter_usage").GetRawText());
        Assert.Equal(
            """[{"name":"ASI2600MM","frame_count":4,"integration_seconds":1200}]""",
            stats.GetProperty("cameras").GetRawText());
        Assert.Equal(
            """[{"name":"RC8","frame_count":4,"integration_seconds":1200},{"name":"FRA600","frame_count":2,"integration_seconds":600}]""",
            stats.GetProperty("telescopes").GetRawText());
    }

    [Fact]
    public async Task FilterAndEquipmentNames_AreFoldedThroughTheAliasMap()
    {
        await using var host = await SeededAsync();
        host.Settings.SaveEquipment(new EquipmentSettings
        {
            Telescopes = new Dictionary<string, EquipmentItemSettings>
            {
                ["Ritchey 8"] = new() { Aliases = ["RC8", "FRA600"] },
            },
        });

        var stats = await host.JsonAsync("/api/v1/stats");

        Assert.Equal(
            """[{"name":"Ritchey 8","frame_count":6,"integration_seconds":1800}]""",
            stats.GetProperty("telescopes").GetRawText());
    }

    [Fact]
    public async Task Site_ComesFromTheSettings_WhenALatitudeIsSet()
    {
        await using var host = await SeededAsync();
        host.Settings.MutateGeneral(general => general with
        {
            ObserverLatitude = 41.25,
            ObserverLongitude = -95.5,
            AstroBinBortle = 6,
        });

        var site = (await host.JsonAsync("/api/v1/stats")).GetProperty("site");

        Assert.Equal("""{"latitude":41.25,"longitude":-95.5,"bortle":6}""", site.GetRawText());
    }

    [Fact]
    public async Task Site_WithABortleClassAlone_HasNullCoordinates()
    {
        await using var host = await LibraryTestHost.StartAsync();
        host.Settings.MutateGeneral(general => general with { AstroBinBortle = 4 });

        var site = (await host.JsonAsync("/api/v1/stats")).GetProperty("site");

        Assert.Equal("""{"latitude":null,"longitude":null,"bortle":4}""", site.GetRawText());
    }

    [Fact]
    public async Task Site_WithALongitudeAlone_IsNull_AsOnTheWeb()
    {
        await using var host = await LibraryTestHost.StartAsync();
        host.Settings.MutateGeneral(general => general with { ObserverLongitude = -95.5 });

        var stats = await host.JsonAsync("/api/v1/stats");

        Assert.Equal(JsonValueKind.Null, stats.GetProperty("site").ValueKind);
    }
}
