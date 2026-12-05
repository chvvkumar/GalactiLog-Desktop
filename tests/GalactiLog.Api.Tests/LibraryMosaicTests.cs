using System.Net;
using System.Text.Json;
using GalactiLog.Api.Services.Library;
using GalactiLog.Api.Tests.TestSupport;
using GalactiLog.Data.Queries;
using Xunit;

namespace GalactiLog.Api.Tests;

// GET /api/v1/mosaics and /api/v1/mosaics/{id} over a real library database, and the rules that
// turn a desktop panel, which names no target, into the web's panel, which names one.
public class LibraryMosaicTests
{
    private static readonly DateOnly First = new(2026, 3, 1);
    private static readonly DateOnly Second = new(2026, 3, 2);

    private sealed record Seed(Guid Mosaic, Guid Nebula, Guid Pelican, Guid One, Guid Two, Guid Three);

    // Panel 1 counts two targets: six frames of the nebula (four Ha that carry a pointing, two
    // OIII that do not) and one of the Pelican. Panel 2 counts three L frames of the Pelican with
    // no pointing. Panel 3 has no nights at all.
    private static Seed Seeded(LibraryTestHost host)
    {
        var nebula = host.AddTarget("NGC 7000", target => (target.Ra, target.Dec) = (314.7, 44.3));
        var pelican = host.AddTarget("Pelican", target => (target.Ra, target.Dec) = (312.75, 44.37));

        var pointings = new (double Ra, double Dec)[] { (314.6, 44.3), (314.0, 44.0), (314.4, 44.2), (314.2, 44.1) };
        foreach (var (ra, dec) in pointings)
        {
            host.AddFrame(nebula.Id, First, image => (image.PanelLabel, image.FilterUsed, image.RaDeg, image.DecDeg) = ("Panel 1", "Ha", ra, dec));
        }

        host.AddFrames(2, nebula.Id, First, image => (image.PanelLabel, image.FilterUsed) = ("Panel 1", "OIII"));
        host.AddFrames(1, pelican.Id, Second, image => image.FilterUsed = "Ha");
        host.AddFrames(3, pelican.Id, First, image => (image.PanelLabel, image.FilterUsed) = ("Panel 2", "L"));

        // Not the mosaic's: a dark, and a night no panel includes.
        host.AddFrames(2, nebula.Id, First, image => (image.PanelLabel, image.ImageType) = ("Panel 1", "DARK"));
        host.AddFrames(5, nebula.Id, new DateOnly(2026, 4, 1), image => image.FilterUsed = "SII");

        var mosaic = host.Mosaics.Create("North America");
        host.Mosaics.SetNotes(mosaic, "Two nights so far.");
        var one = host.Mosaics.AddPanel(mosaic, "Panel 1");
        var two = host.Mosaics.AddPanel(mosaic, "Panel 2");
        var three = host.Mosaics.AddPanel(mosaic, "Panel 3");
        host.Mosaics.IncludeNight(one, nebula.Id, First, "Panel 1");
        host.Mosaics.IncludeNight(one, pelican.Id, Second, null);
        host.Mosaics.IncludeNight(two, pelican.Id, First, "Panel 2");
        return new Seed(mosaic, nebula.Id, pelican.Id, one, two, three);
    }

    [Fact]
    public async Task List_WithNoMosaics_IsAnEmptyList()
    {
        await using var host = await LibraryTestHost.StartAsync();

        Assert.Equal("[]", await host.BodyAsync("/api/v1/mosaics"));
    }

    [Fact]
    public async Task List_CarriesTheWebsNineFields_InNameOrder()
    {
        await using var host = await LibraryTestHost.StartAsync();
        var seed = Seeded(host);
        var empty = host.Mosaics.Create("Andromeda wide");

        var body = await host.BodyAsync("/api/v1/mosaics");

        // Panels of 2100, 900 and 0 seconds: (1 + 900/2100 + 0) / 3 = 47.6 percent.
        Assert.Equal(
            $$"""[{"id":"{{empty}}","name":"Andromeda wide","notes":null,"panel_count":0,"total_integration_seconds":0,"total_frames":0,"completion_pct":0,"first_session":null,"last_session":null},""" +
            $$"""{"id":"{{seed.Mosaic}}","name":"North America","notes":"Two nights so far.","panel_count":3,"total_integration_seconds":3000,"total_frames":10,"completion_pct":47.6,"first_session":"2026-03-01","last_session":"2026-03-02"}]""",
            body);
    }

    [Fact]
    public async Task Detail_CarriesTheWebsFields_AndItsTotalsAreThePanelsSummed()
    {
        await using var host = await LibraryTestHost.StartAsync();
        var seed = Seeded(host);

        var mosaic = await host.JsonAsync($"/api/v1/mosaics/{seed.Mosaic}");

        Assert.Equal(
            ["id", "name", "notes", "total_integration_seconds", "total_frames", "available_filters", "panels"],
            JsonAssert.Names(mosaic));
        Assert.Equal(seed.Mosaic.ToString(), mosaic.GetProperty("id").GetString());
        Assert.Equal("North America", mosaic.GetProperty("name").GetString());
        Assert.Equal("Two nights so far.", mosaic.GetProperty("notes").GetString());
        Assert.Equal(3000, mosaic.GetProperty("total_integration_seconds").GetDouble());
        Assert.Equal(10, mosaic.GetProperty("total_frames").GetInt32());

        // Ha 1500 s, L 900 s, OIII 600 s. SII is on a night no panel includes.
        Assert.Equal("""["Ha","L","OIII"]""", mosaic.GetProperty("available_filters").GetRawText());
        Assert.Equal(
            new[] { seed.One.ToString(), seed.Two.ToString(), seed.Three.ToString() },
            mosaic.GetProperty("panels").EnumerateArray().Select(panel => panel.GetProperty("panel_id").GetString()));
    }

    [Fact]
    public async Task APanelOfTwoTargets_NamesTheOneWithMoreIntegration_AndIsWhereItsFramesPoint()
    {
        await using var host = await LibraryTestHost.StartAsync();
        var seed = Seeded(host);

        var panel = (await host.JsonAsync($"/api/v1/mosaics/{seed.Mosaic}")).GetProperty("panels")[0];

        Assert.Equal(
            [
                "panel_id", "target_id", "target_name", "panel_label", "sort_order", "position",
                "total_integration_seconds", "total_frames", "filter_totals", "last_session_date",
            ],
            JsonAssert.Names(panel));
        Assert.Equal(seed.Nebula.ToString(), panel.GetProperty("target_id").GetString());
        Assert.Equal("NGC 7000", panel.GetProperty("target_name").GetString());
        Assert.Equal("Panel 1", panel.GetProperty("panel_label").GetString());
        Assert.Equal(0, panel.GetProperty("sort_order").GetInt32());

        // The upper median of the four frames that carry a pointing, each axis on its own; not
        // the catalogued position of NGC 7000.
        Assert.Equal("""{"ra":314.4,"dec":44.2}""", panel.GetProperty("position").GetRawText());
        Assert.Equal(2100, panel.GetProperty("total_integration_seconds").GetDouble());
        Assert.Equal(7, panel.GetProperty("total_frames").GetInt32());
        Assert.Equal("""{"Ha":1500,"OIII":600}""", panel.GetProperty("filter_totals").GetRawText());
        Assert.Equal("2026-03-02", panel.GetProperty("last_session_date").GetString());
    }

    [Fact]
    public async Task APanelWhoseFramesCarryNoPointing_IsAtItsTargetsCataloguedPosition()
    {
        await using var host = await LibraryTestHost.StartAsync();
        var seed = Seeded(host);

        var panel = (await host.JsonAsync($"/api/v1/mosaics/{seed.Mosaic}")).GetProperty("panels")[1];

        Assert.Equal(seed.Pelican.ToString(), panel.GetProperty("target_id").GetString());
        Assert.Equal("Pelican", panel.GetProperty("target_name").GetString());
        Assert.Equal("""{"ra":312.75,"dec":44.37}""", panel.GetProperty("position").GetRawText());
        Assert.Equal("""{"L":900}""", panel.GetProperty("filter_totals").GetRawText());
        Assert.Equal("2026-03-01", panel.GetProperty("last_session_date").GetString());
    }

    [Fact]
    public async Task APanelWithNoNights_NamesNoTarget_AndInventsNothing()
    {
        await using var host = await LibraryTestHost.StartAsync();
        var seed = Seeded(host);

        var panel = (await host.JsonAsync($"/api/v1/mosaics/{seed.Mosaic}")).GetProperty("panels")[2];

        Assert.Equal(
            $$"""{"panel_id":"{{seed.Three}}","target_id":"","target_name":"","panel_label":"Panel 3","sort_order":2,"position":{"ra":null,"dec":null},"total_integration_seconds":0,"total_frames":0,"filter_totals":{},"last_session_date":null}""",
            panel.GetRawText());
    }

    [Fact]
    public async Task AnUnknownMosaic_Is404MosaicNotFound()
    {
        await using var host = await LibraryTestHost.StartAsync();
        Seeded(host);

        var response = await host.GetAsync($"/api/v1/mosaics/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("Mosaic not found", await ApiTestHost.DetailAsync(response));
    }

    [Fact]
    public async Task AMosaicId_ThatIsNotAUuid_Is422()
    {
        await using var host = await LibraryTestHost.StartAsync();

        var response = await host.GetAsync("/api/v1/mosaics/obj:North%20America");

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
    }

    // ---- the projection's own rules, on values no seeded library produces ---------------

    [Theory]
    [InlineData(new double[0], 0)]
    [InlineData(new[] { 0d, 0d }, 0)]
    [InlineData(new[] { 3600d }, 100)]
    [InlineData(new[] { 3600d, 1800d }, 75)]
    [InlineData(new[] { 2100d, 900d, 0d }, 47.6)]
    [InlineData(new[] { 300d, 300d, 300d }, 100)]
    [InlineData(new[] { double.NaN, 300d }, 0)]
    public void CompletionPct_IsTheMeanShareOfTheLeadingPanel_ToOneDecimal(double[] panelSeconds, double expected)
    {
        Assert.Equal(expected, MosaicProjection.CompletionPct(panelSeconds));
    }

    [Fact]
    public void PrimaryTarget_OnATie_IsTheFirstByName_AndFallsBackToTheNightsOnOffer()
    {
        var alpha = (Id: Guid.NewGuid(), Name: "alpha");
        var beta = (Id: Guid.NewGuid(), Name: "Beta");
        static PanelNight Night((Guid Id, string Name) target, int day, double seconds)
            => new(target.Id, target.Name, new DateOnly(2026, 3, day), null, new Dictionary<string, int>(), 1, seconds);

        var tied = Panel(included: [Night(beta, 1, 600), Night(alpha, 2, 300), Night(alpha, 3, 300)], available: []);
        var offered = Panel(included: [], available: [Night(alpha, 1, 300), Night(beta, 2, 900)]);
        var bare = Panel(included: [], available: []);

        Assert.Equal(alpha, MosaicProjection.PrimaryTarget(tied));
        Assert.Equal(beta, MosaicProjection.PrimaryTarget(offered));
        Assert.Null(MosaicProjection.PrimaryTarget(bare));
    }

    [Fact]
    public void ANumberThatIsNotFinite_ReadsNullOrZero_AndTheProjectedDetailSerializes()
    {
        Assert.Null(Finite.OrNull(double.NaN));
        Assert.Null(Finite.OrNull(double.PositiveInfinity));
        Assert.Null(Finite.OrNull(null));
        Assert.Equal(1.5, Finite.OrNull(1.5));
        Assert.Equal(0, Finite.OrZero(double.NegativeInfinity));

        var panel = Panel(included: [], available: []) with
        {
            IntegrationSeconds = double.NaN,
            IntegrationByFilter = new Dictionary<string, double> { ["Ha"] = double.PositiveInfinity },
        };
        var detail = new MosaicDetail(Guid.NewGuid(), "Broken", null, 0, double.NaN, 0, null, null, [], [panel], []);
        var pointing = new MosaicPointing(
            new Dictionary<Guid, SkyPoint> { [panel.Id] = new(double.NaN, double.NegativeInfinity) },
            new Dictionary<Guid, SkyPoint>());

        var json = JsonSerializer.Serialize(MosaicProjection.Detail(detail, pointing), ApiJson.Options);
        var summary = JsonSerializer.Serialize(MosaicProjection.Summary(detail), ApiJson.Options);

        Assert.Contains("""  "position":{"ra":null,"dec":null}""".Trim(), json, StringComparison.Ordinal);
        Assert.Contains("\"filter_totals\":{\"Ha\":0}", json, StringComparison.Ordinal);
        Assert.Contains("\"completion_pct\":0", summary, StringComparison.Ordinal);
    }

    private static PanelDetail Panel(IReadOnlyList<PanelNight> included, IReadOnlyList<PanelNight> available)
        => new(
            Guid.NewGuid(), "Panel", 0, null, null, 0, false,
            [.. included.Select(night => night.TargetId).Distinct()],
            [.. included.Select(night => night.TargetName).Distinct()],
            included.Sum(night => night.IntegrationSeconds), included.Sum(night => night.Frames),
            included.Count, available.Count, 0, included, available, new Dictionary<string, double>());
}
