using System.Net;
using System.Text.Json;
using GalactiLog.Api.Services;
using GalactiLog.Data;
using GalactiLog.Data.Tests;
using Xunit;

namespace GalactiLog.Api.Tests;

// The targets service through HTTP, over the hand-written library of TargetsApiFixture. Each case
// asserts the web's field names and the values the rows work out to, so a failure here is a
// client of the web API reading something different from the desktop.
public class TargetsServiceTests
{
    private static string[] Strings(JsonElement array) => [.. array.EnumerateArray().Select(item => item.GetString()!)];

    private static string[] Names(JsonElement page) => [.. page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("name").GetString()!)];

    private static void AssertNull(JsonElement owner, string name)
        => Assert.Equal(JsonValueKind.Null, owner.GetProperty(name).ValueKind);

    // ---- the list ------------------------------------------------------------------------

    [Fact]
    public async Task List_HoldsOnlyResolvedUnmergedTargetsWithLightFrames_ByIntegrationDescending()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (page, text) = await fixture.JsonAsync("/api/v1/targets");

        Assert.Equal(new[] { "Sh2-129", "M 31", "NGC 7000" }, Names(page));
        Assert.Equal(3, page.GetProperty("total").GetInt32());
        Assert.Equal(1, page.GetProperty("page").GetInt32());
        Assert.Equal(50, page.GetProperty("page_size").GetInt32());
        Assert.DoesNotContain("obj:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Mystery Blob", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Merged Away", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Empty Field", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_AnItemCarriesIdentityPositionAndTotalsOverEveryLightFrame()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (page, _) = await fixture.JsonAsync("/api/v1/targets?sort_by=name&sort_dir=asc");
        var m31 = page.GetProperty("items")[0];

        Assert.Equal(fixture.M31.Id.ToString("D"), m31.GetProperty("id").GetString());
        Assert.Equal("M 31", m31.GetProperty("name").GetString());
        Assert.Equal(new[] { "NGC 224", "Andromeda" }, Strings(m31.GetProperty("other_names")));
        Assert.Equal("M 31", m31.GetProperty("catalog_id").GetString());
        Assert.Equal("Andromeda Galaxy", m31.GetProperty("common_name").GetString());
        Assert.Equal(10.6847, m31.GetProperty("position").GetProperty("ra").GetDouble());
        Assert.Equal(41.269, m31.GetProperty("position").GetProperty("dec").GetDouble());
        Assert.Equal("G", m31.GetProperty("object_type").GetString());

        // The DARK frame is not counted; the frame with no capture time is.
        Assert.Equal(900, m31.GetProperty("total_integration_seconds").GetDouble());
        Assert.Equal(6, m31.GetProperty("total_frames").GetInt32());

        // "H-alpha" folds into Ha, and the stored "RC8 f/8" is listed as RC8.
        var totals = m31.GetProperty("filter_totals");
        Assert.Equal(3, totals.EnumerateObject().Count());
        Assert.Equal(600, totals.GetProperty("Ha").GetDouble());
        Assert.Equal(120, totals.GetProperty("OIII").GetDouble());
        Assert.Equal(180, totals.GetProperty("L").GetDouble());
        Assert.Equal(new[] { "ASI2600MM", "ASI294MC", "FRA600", "RC8" }, Strings(m31.GetProperty("equipment")));
        Assert.Equal("2026-03-01", m31.GetProperty("first_night").GetString());
        Assert.Equal("2026-03-05", m31.GetProperty("last_night").GetString());

        // A target with nothing recorded answers nulls and empties, never placeholders.
        var sh2 = page.GetProperty("items")[2];
        AssertNull(sh2, "catalog_id");
        AssertNull(sh2.GetProperty("position"), "ra");
        Assert.Empty(Strings(sh2.GetProperty("equipment")));
        Assert.Empty(sh2.GetProperty("filter_totals").EnumerateObject());
    }

    [Theory]
    [InlineData("sort_by=integration&sort_dir=asc", "NGC 7000", "M 31", "Sh2-129")]
    [InlineData("sort_by=name&sort_dir=asc", "M 31", "NGC 7000", "Sh2-129")]
    [InlineData("sort_by=name&sort_dir=desc", "Sh2-129", "NGC 7000", "M 31")]
    [InlineData("sort_by=lastSession&sort_dir=desc", "Sh2-129", "M 31", "NGC 7000")]
    [InlineData("sort_by=lastSession&sort_dir=asc", "NGC 7000", "M 31", "Sh2-129")]
    // No equipment sorts lowest; then "ASI2600MM ASI294MC FRA600 RC8" before "ASI294MC FRA600".
    [InlineData("sort_by=equipment&sort_dir=asc", "Sh2-129", "M 31", "NGC 7000")]
    [InlineData("sort_by=equipment&sort_dir=desc", "NGC 7000", "M 31", "Sh2-129")]
    public async Task List_SortsByTheWebsFourKeys(string query, params string[] expected)
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (page, _) = await fixture.JsonAsync($"/api/v1/targets?{query}");

        Assert.Equal(expected, Names(page));
    }

    [Fact]
    public async Task List_Pages_AndTotalCountsEveryTarget()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (second, _) = await fixture.JsonAsync("/api/v1/targets?page=2&page_size=2");
        var (beyond, _) = await fixture.JsonAsync("/api/v1/targets?page=9&page_size=2");

        Assert.Equal(new[] { "NGC 7000" }, Names(second));
        Assert.Equal(3, second.GetProperty("total").GetInt32());
        Assert.Equal(2, second.GetProperty("page").GetInt32());
        Assert.Equal(2, second.GetProperty("page_size").GetInt32());
        Assert.Empty(Names(beyond));
        Assert.Equal(3, beyond.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task List_OfAnEmptyLibrary_IsAnEmptyPage()
    {
        await using var fixture = await TargetsApiFixture.StartAsync(seed: false);

        var (page, _) = await fixture.JsonAsync("/api/v1/targets");

        Assert.Empty(Names(page));
        Assert.Equal(0, page.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task List_WithoutANightWindow_SaysItsTotalsCoverAllFrames()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (page, _) = await fixture.JsonAsync("/api/v1/targets");

        Assert.Equal("all_frames", page.GetProperty("totals_scope").GetString());
    }

    [Fact]
    public async Task List_InANightWindow_CountsOnlyThatWindowsFrames_AndLeavesOutTargetsWithNone()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        // M 31's first night only: three of its six frames, one rig, two filters.
        var (page, _) = await fixture.JsonAsync("/api/v1/targets?date_from=2026-03-01&date_to=2026-03-01");

        Assert.Equal(new[] { "M 31" }, Names(page));
        Assert.Equal(1, page.GetProperty("total").GetInt32());
        Assert.Equal("matching_frames", page.GetProperty("totals_scope").GetString());
        var m31 = page.GetProperty("items")[0];
        Assert.Equal(720, m31.GetProperty("total_integration_seconds").GetDouble());
        Assert.Equal(3, m31.GetProperty("total_frames").GetInt32());
        var totals = m31.GetProperty("filter_totals");
        Assert.Equal(2, totals.EnumerateObject().Count());
        Assert.Equal(600, totals.GetProperty("Ha").GetDouble());
        Assert.Equal(120, totals.GetProperty("OIII").GetDouble());
        Assert.Equal(new[] { "ASI2600MM", "RC8" }, Strings(m31.GetProperty("equipment")));
        Assert.Equal("2026-03-01", m31.GetProperty("first_night").GetString());
        Assert.Equal("2026-03-01", m31.GetProperty("last_night").GetString());
    }

    [Fact]
    public async Task List_AnOpenEndedWindow_BoundsOneSideOnly()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (from, _) = await fixture.JsonAsync("/api/v1/targets?date_from=2026-03-05&sort_by=name&sort_dir=asc");
        var (to, _) = await fixture.JsonAsync("/api/v1/targets?date_to=2026-02-28");

        Assert.Equal(new[] { "M 31", "Sh2-129" }, Names(from));
        var m31 = from.GetProperty("items")[0];
        Assert.Equal(180, m31.GetProperty("total_integration_seconds").GetDouble());
        Assert.Equal(new[] { "ASI294MC", "FRA600" }, Strings(m31.GetProperty("equipment")));
        Assert.Equal("2026-03-05", m31.GetProperty("first_night").GetString());
        Assert.Equal(new[] { "NGC 7000" }, Names(to));
    }

    [Theory]
    [InlineData("date_from=2026-13-01")]
    [InlineData("date_to=yesterday")]
    public async Task List_ANightThatIsNotADate_Is400(string query)
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var response = await fixture.GetAsync($"/api/v1/targets?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- one target ----------------------------------------------------------------------

    [Fact]
    public async Task Detail_CarriesTheHeaderTheTotalsAndTheAverages()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (detail, text) = await fixture.JsonAsync($"/api/v1/targets/{fixture.M31.Id}");

        Assert.Equal(fixture.M31.Id.ToString("D"), detail.GetProperty("id").GetString());
        Assert.Equal("M 31", detail.GetProperty("name").GetString());
        Assert.Equal(new[] { "NGC 224", "Andromeda" }, Strings(detail.GetProperty("other_names")));
        Assert.Equal("M 31", detail.GetProperty("catalog_id").GetString());
        Assert.Equal("Andromeda Galaxy", detail.GetProperty("common_name").GetString());
        Assert.Equal(10.6847, detail.GetProperty("position").GetProperty("ra").GetDouble());
        Assert.Equal("G", detail.GetProperty("object_type").GetString());
        Assert.Equal(900, detail.GetProperty("total_integration_seconds").GetDouble());
        Assert.Equal(6, detail.GetProperty("total_frames").GetInt32());
        Assert.Equal(600, detail.GetProperty("filter_totals").GetProperty("Ha").GetDouble());
        Assert.Equal(180, detail.GetProperty("filter_totals").GetProperty("L").GetDouble());
        Assert.Equal(new[] { "ASI2600MM", "ASI294MC", "FRA600", "RC8" }, Strings(detail.GetProperty("equipment")));
        Assert.Equal("2026-03-01", detail.GetProperty("first_night").GetString());
        Assert.Equal("2026-03-05", detail.GetProperty("last_night").GetString());
        Assert.Equal("And", detail.GetProperty("constellation").GetString());
        Assert.Equal(3.44, detail.GetProperty("v_mag").GetDouble());
        Assert.Equal(13.5, detail.GetProperty("surface_brightness").GetDouble());
        Assert.Equal(190, detail.GetProperty("size_major").GetDouble());
        Assert.Equal(60, detail.GetProperty("size_minor").GetDouble());
        Assert.Equal(2, detail.GetProperty("session_count").GetInt32());
        Assert.Equal(new[] { "Ha", "L", "OIII" }, Strings(detail.GetProperty("filters_used")));

        // Means over the frames that carry the value: HFR 2, 3 and 4; the two with a plate scale
        // of 1.5 are 3.0 and 4.5 arcseconds.
        Assert.Equal(3.0, detail.GetProperty("avg_hfr").GetDouble(), 9);
        Assert.Equal(3.75, detail.GetProperty("avg_hfr_arcsec").GetDouble(), 9);
        Assert.Equal(3.5, detail.GetProperty("avg_fwhm_arcsec").GetDouble(), 9);
        Assert.Equal(0.35, detail.GetProperty("avg_eccentricity").GetDouble(), 9);
        Assert.Equal(0.6, detail.GetProperty("avg_guiding_rms_arcsec").GetDouble(), 9);
        Assert.Equal(150, detail.GetProperty("avg_detected_stars").GetDouble(), 9);
        Assert.Equal("vB,eL,vmE", detail.GetProperty("catalog_description").GetString());
        Assert.Equal("Andromeda Galaxy", detail.GetProperty("catalog_notes").GetString());
        Assert.Equal("Needs more Ha.", detail.GetProperty("notes").GetString());

        // The catalog has no angle, so the newest frame's rotation stands in. No distance is stored.
        Assert.Equal(123.5, detail.GetProperty("position_angle").GetDouble());
        AssertNull(detail, "distance_pc");

        Assert.DoesNotContain("GalactiLogFixture", text, StringComparison.Ordinal);
        Assert.DoesNotContain("reference/m31.jpg", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Detail_ANumberThatIsNotFinite_IsNull_NotA500()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();
        var target = LibrarySeeder.AddTarget(fixture.ConnectionString, "Broken", row => row.VMag = double.PositiveInfinity);
        fixture.AddFrame(target, TargetsApiFixture.FirstNight, frame =>
        {
            frame.Fwhm = double.PositiveInfinity;
            frame.MedianHfr = double.NegativeInfinity;
        });

        var (detail, _) = await fixture.JsonAsync($"/api/v1/targets/{target.Id}");
        var (frames, _) = await fixture.JsonAsync($"/api/v1/targets/{target.Id}/frames");
        var (session, _) = await fixture.JsonAsync($"/api/v1/targets/{target.Id}/sessions/2026-03-01");

        AssertNull(detail, "v_mag");
        AssertNull(detail, "avg_fwhm_arcsec");
        AssertNull(detail, "avg_hfr");
        AssertNull(frames.GetProperty("items")[0], "fwhm_arcsec");
        AssertNull(frames.GetProperty("items")[0], "hfr");
        AssertNull(session, "fwhm_arcsec");
        AssertNull(session, "median_hfr");
    }

    [Theory]
    [InlineData("")]
    [InlineData("/sessions")]
    public async Task DetailAndSessions_TellAMergedTargetFromAnUnknownOneAndFromOneWithNoFrames(string suffix)
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        await fixture.AssertNotFoundAsync($"/api/v1/targets/{Guid.NewGuid()}{suffix}", "Target not found");
        await fixture.AssertNotFoundAsync($"/api/v1/targets/{fixture.MergedAway.Id}{suffix}", "Target has been merged");
        await fixture.AssertNotFoundAsync($"/api/v1/targets/{fixture.EmptyField.Id}{suffix}", "No images found for this target");
    }

    [Theory]
    [InlineData("/sessions/2026-03-01")]
    [InlineData("/frames")]
    [InlineData("/export")]
    [InlineData("/thumbnail")]
    public async Task TheOtherRoutes_AnswerTargetNotFound_ForAnUnknownAndForAMergedTarget(string suffix)
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        await fixture.AssertNotFoundAsync($"/api/v1/targets/{Guid.NewGuid()}{suffix}", "Target not found");
        await fixture.AssertNotFoundAsync($"/api/v1/targets/{fixture.MergedAway.Id}{suffix}", "Target not found");
    }

    // ---- sessions ------------------------------------------------------------------------

    [Fact]
    public async Task Sessions_AreOnePerNight_NewestFirst()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (sessions, _) = await fixture.JsonAsync($"/api/v1/targets/{fixture.M31.Id}/sessions");

        Assert.Equal(2, sessions.GetArrayLength());
        var newest = sessions[0];
        Assert.Equal("2026-03-05", newest.GetProperty("date").GetString());
        Assert.Equal(3, newest.GetProperty("frames").GetInt32());
        Assert.Equal(180, newest.GetProperty("integration_seconds").GetDouble());
        Assert.Equal(new[] { "L" }, Strings(newest.GetProperty("filters")));
        Assert.Equal(new[] { "FRA600", "ASI294MC" }, Strings(newest.GetProperty("equipment")));

        var oldest = sessions[1];
        Assert.Equal("2026-03-01", oldest.GetProperty("date").GetString());
        Assert.Equal(3, oldest.GetProperty("frames").GetInt32());
        Assert.Equal(720, oldest.GetProperty("integration_seconds").GetDouble());
        Assert.Equal(new[] { "Ha", "OIII" }, Strings(oldest.GetProperty("filters")));
        Assert.Equal(new[] { "RC8", "ASI2600MM" }, Strings(oldest.GetProperty("equipment")));
    }

    [Fact]
    public async Task Session_CarriesTheNightsMediansFiltersAndNote()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();
        LibrarySeeder.AddSessionNote(fixture.ConnectionString, fixture.M31.Id, TargetsApiFixture.FirstNight, "Clear, some wind.");

        var (session, text) = await fixture.JsonAsync($"/api/v1/targets/{fixture.M31.Id}/sessions/2026-03-01");

        Assert.Equal("M 31", session.GetProperty("target_name").GetString());
        Assert.Equal("2026-03-01", session.GetProperty("date").GetString());
        Assert.Equal(3, session.GetProperty("frames").GetInt32());
        Assert.Equal(720, session.GetProperty("integration_seconds").GetDouble());
        Assert.Equal("ASI2600MM", session.GetProperty("equipment").GetProperty("camera").GetString());
        Assert.Equal("RC8", session.GetProperty("equipment").GetProperty("telescope").GetString());
        Assert.Equal(100, session.GetProperty("gain").GetInt32());
        Assert.Equal(30, session.GetProperty("offset").GetInt32());
        Assert.Equal(-9.75, session.GetProperty("sensor_temp").GetDouble(), 9);
        Assert.Equal(new[] { 120d, 300d }, session.GetProperty("exposure_seconds").EnumerateArray().Select(item => item.GetDouble()));
        Assert.Equal("2026-03-01T20:00:00+00:00", session.GetProperty("first_frame_time").GetString());
        Assert.Equal("2026-03-01T20:20:00+00:00", session.GetProperty("last_frame_time").GetString());
        Assert.Equal(3.0, session.GetProperty("median_hfr").GetDouble(), 9);
        Assert.Equal(3.75, session.GetProperty("hfr_arcsec").GetDouble(), 9);
        Assert.Equal(3.5, session.GetProperty("fwhm_arcsec").GetDouble(), 9);
        Assert.Equal(0.35, session.GetProperty("median_eccentricity").GetDouble(), 9);
        Assert.Equal(150, session.GetProperty("median_detected_stars").GetDouble(), 9);
        Assert.Equal(0.6, session.GetProperty("median_guiding_rms_arcsec").GetDouble(), 9);
        Assert.Equal(1.2, session.GetProperty("median_airmass").GetDouble(), 9);
        Assert.Equal(4.5, session.GetProperty("median_ambient_temp").GetDouble(), 9);
        Assert.Equal(55, session.GetProperty("median_humidity").GetDouble(), 9);
        Assert.Equal(15, session.GetProperty("median_cloud_cover").GetDouble(), 9);
        Assert.Equal("Clear, some wind.", session.GetProperty("notes").GetString());

        // One row per canonical filter and exposure length: the two spellings of Ha are one row.
        var filters = session.GetProperty("filters");
        Assert.Equal(2, filters.GetArrayLength());
        Assert.Equal("Ha", filters[0].GetProperty("filter").GetString());
        Assert.Equal(2, filters[0].GetProperty("frames").GetInt32());
        Assert.Equal(600, filters[0].GetProperty("integration_seconds").GetDouble());
        Assert.Equal(300, filters[0].GetProperty("exposure_seconds").GetDouble());
        Assert.Equal(2.5, filters[0].GetProperty("median_hfr").GetDouble(), 9);
        Assert.Equal(0.35, filters[0].GetProperty("median_eccentricity").GetDouble(), 9);
        Assert.Equal("OIII", filters[1].GetProperty("filter").GetString());
        Assert.Equal(1, filters[1].GetProperty("frames").GetInt32());
        AssertNull(filters[1], "median_eccentricity");

        Assert.DoesNotContain("SECRET", text, StringComparison.Ordinal);
        Assert.DoesNotContain("GalactiLogFixture", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Session_WithNothingRecorded_AnswersNulls()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (session, _) = await fixture.JsonAsync($"/api/v1/targets/{fixture.Sh2129.Id}/sessions/2026-04-01");

        Assert.Equal(4, session.GetProperty("frames").GetInt32());
        AssertNull(session.GetProperty("equipment"), "camera");
        AssertNull(session.GetProperty("equipment"), "telescope");
        Assert.Empty(session.GetProperty("filters").EnumerateArray());
        AssertNull(session, "gain");
        AssertNull(session, "offset");
        AssertNull(session, "median_hfr");
        AssertNull(session, "hfr_arcsec");
        AssertNull(session, "notes");
    }

    [Fact]
    public async Task Session_OnANightWithNoLightFrame_Is404()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        await fixture.AssertNotFoundAsync(
            $"/api/v1/targets/{fixture.M31.Id}/sessions/2026-03-02", "No images found for this session");
        await fixture.AssertNotFoundAsync(
            $"/api/v1/targets/{fixture.EmptyField.Id}/sessions/2026-03-01", "No images found for this session");
    }

    // ---- frames --------------------------------------------------------------------------

    [Fact]
    public async Task Frames_AreTheLightFramesInCaptureOrder_TheUndatedOneLast()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (page, text) = await fixture.JsonAsync($"/api/v1/targets/{fixture.M31.Id}/frames");

        Assert.Equal(6, page.GetProperty("total").GetInt32());
        Assert.Equal(1, page.GetProperty("page").GetInt32());
        Assert.Equal(200, page.GetProperty("page_size").GetInt32());
        Assert.Equal(
            fixture.M31Frames.Select(frame => frame.Id.ToString("D")),
            page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetString()));

        var first = page.GetProperty("items")[0];
        Assert.Equal("2026-03-01T20:00:00+00:00", first.GetProperty("capture_time").GetString());
        Assert.Equal("2026-03-01", first.GetProperty("session_date").GetString());

        // The filter is the canonical name; the telescope is the stored spelling, as the web's is.
        Assert.Equal("Ha", first.GetProperty("filter").GetString());
        Assert.Equal("RC8 f/8", first.GetProperty("telescope").GetString());
        Assert.Equal("ASI2600MM", first.GetProperty("camera").GetString());
        Assert.Equal(300, first.GetProperty("exposure_seconds").GetDouble());
        Assert.Equal(2.0, first.GetProperty("hfr").GetDouble());
        Assert.Equal(3.0, first.GetProperty("fwhm_arcsec").GetDouble());
        Assert.Equal(0.30, first.GetProperty("eccentricity").GetDouble());
        Assert.Equal("header", first.GetProperty("eccentricity_source").GetString());
        Assert.Equal(100, first.GetProperty("star_count").GetInt32());
        Assert.Equal(0.5, first.GetProperty("guiding_rms_arcsec").GetDouble());
        Assert.Equal(100, first.GetProperty("gain").GetInt32());
        Assert.Equal(-10, first.GetProperty("sensor_temp").GetDouble());
        Assert.Equal(21.2, first.GetProperty("sky_quality").GetDouble());
        Assert.Equal(1.1, first.GetProperty("airmass").GetDouble());
        AssertNull(first, "hfr_stdev");

        Assert.Equal("2026-03-01T20:10:00.500000+00:00", page.GetProperty("items")[1].GetProperty("capture_time").GetString());
        AssertNull(page.GetProperty("items")[5], "capture_time");

        Assert.DoesNotContain("GalactiLogFixture", text, StringComparison.Ordinal);
        Assert.DoesNotContain(".fits", text, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", text, StringComparison.Ordinal);
        Assert.DoesNotContain("thumbs/", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Frames_Page_AndATargetWithNoFrameIsAnEmptyPage()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (second, _) = await fixture.JsonAsync($"/api/v1/targets/{fixture.M31.Id}/frames?page=2&page_size=4");
        var (none, _) = await fixture.JsonAsync($"/api/v1/targets/{fixture.EmptyField.Id}/frames");

        Assert.Equal(
            fixture.M31Frames.Skip(4).Select(frame => frame.Id.ToString("D")),
            second.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetString()));
        Assert.Equal(6, second.GetProperty("total").GetInt32());
        Assert.Equal(2, second.GetProperty("page").GetInt32());
        Assert.Equal(4, second.GetProperty("page_size").GetInt32());
        Assert.Empty(none.GetProperty("items").EnumerateArray());
        Assert.Equal(0, none.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Frames_CarryTheirPointing_AndNullsWhereNoneWasRecorded()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();
        var pointed = fixture.AddFrame(fixture.M31, new DateOnly(2026, 3, 9), frame =>
        {
            frame.CaptureDate = new DateTime(2026, 3, 9, 21, 0, 0);
            frame.RaDeg = 83.82;
            frame.DecDeg = -6.99;
            frame.RotatorPosition = 271.25;
            frame.PierSide = "West";
        });

        var (page, _) = await fixture.JsonAsync($"/api/v1/targets/{fixture.M31.Id}/frames");
        var items = page.GetProperty("items").EnumerateArray().ToList();
        var frame = items.Single(item => item.GetProperty("id").GetString() == pointed.Id.ToString("D"));

        Assert.Equal(83.82, frame.GetProperty("ra_deg").GetDouble());
        Assert.Equal(-6.99, frame.GetProperty("dec_deg").GetDouble());
        Assert.Equal(271.25, frame.GetProperty("rotator_position").GetDouble());
        Assert.Equal("West", frame.GetProperty("pier_side").GetString());

        AssertNull(items[0], "ra_deg");
        AssertNull(items[0], "dec_deg");
        AssertNull(items[0], "rotator_position");
        AssertNull(items[0], "pier_side");
    }

    [Fact]
    public async Task Frames_InANightWindow_AreOnlyThatWindowsFrames_AndTheTotalCountsThem()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();
        using var service = new TargetsApi(
            new DatabaseConnectionString(fixture.ConnectionString),
            fixture.Settings,
            fixture.Thumbnails,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<TargetsApi>.Instance);
        var second = TargetsApiFixture.SecondNight;

        var window = await service.ListFramesAsync(fixture.M31.Id, 1, 50, new NightRange(second, second), CancellationToken.None);
        var paged = await service.ListFramesAsync(fixture.M31.Id, 2, 2, new NightRange(second, null), CancellationToken.None);
        var before = await service.ListFramesAsync(fixture.M31.Id, 1, 50, new NightRange(null, TargetsApiFixture.FirstNight), CancellationToken.None);
        var crossed = await service.ListFramesAsync(fixture.M31.Id, 1, 50, new NightRange(second, TargetsApiFixture.FirstNight), CancellationToken.None);

        Assert.Equal(fixture.M31Frames.Skip(3).Select(frame => frame.Id.ToString("D")), window.Items.Select(item => item.Id));
        Assert.Equal(3, window.Total);
        Assert.All(window.Items, item => Assert.Equal("2026-03-05", item.SessionDate));
        Assert.Equal(fixture.M31Frames.Skip(5).Select(frame => frame.Id.ToString("D")), paged.Items.Select(item => item.Id));
        Assert.Equal(3, paged.Total);
        Assert.Equal(fixture.M31Frames.Take(3).Select(frame => frame.Id.ToString("D")), before.Items.Select(item => item.Id));
        Assert.Empty(crossed.Items);
        Assert.Equal(0, crossed.Total);
    }

    // ---- the export ----------------------------------------------------------------------

    [Fact]
    public async Task Export_IsOneRowPerNightStoredFilterAndExposure()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (export, _) = await fixture.JsonAsync($"/api/v1/targets/{fixture.M31.Id}/export");

        Assert.Equal("M 31", export.GetProperty("target_name").GetString());
        Assert.Equal("M 31", export.GetProperty("catalog_id").GetString());
        Assert.Equal(new[] { "2026-03-01", "2026-03-05" }, Strings(export.GetProperty("dates")));
        Assert.Equal(4, export.GetProperty("bortle").GetInt32());

        // The frame with no capture time is in no row, so this is 840 and not the target's 900.
        Assert.Equal(840, export.GetProperty("total_integration_seconds").GetDouble());

        var equipment = export.GetProperty("equipment");
        Assert.Equal(2, equipment.GetArrayLength());
        Assert.Equal("RC8 f/8", equipment[0].GetProperty("telescope").GetString());
        Assert.Equal("ASI2600MM", equipment[0].GetProperty("camera").GetString());
        Assert.Equal("FRA600", equipment[1].GetProperty("telescope").GetString());

        // Counted for the cameras the export's frames used: the BIAS frame is another camera's.
        var calibration = export.GetProperty("calibration");
        Assert.Equal(2, calibration.GetProperty("darks").GetInt32());
        Assert.Equal(1, calibration.GetProperty("flats").GetInt32());
        Assert.Equal(0, calibration.GetProperty("bias").GetInt32());

        var rows = export.GetProperty("rows");
        Assert.Equal(
            new[] { "2026-03-01|H-alpha", "2026-03-01|Ha", "2026-03-01|OIII", "2026-03-05|L" },
            rows.EnumerateArray().Select(row => $"{row.GetProperty("date").GetString()}|{row.GetProperty("filter").GetString()}"));

        // The stored spelling "H-alpha" finds the id configured for its canonical name.
        var alias = rows[0];
        Assert.Equal(4657, alias.GetProperty("astrobin_filter_id").GetInt32());
        Assert.Equal(1, alias.GetProperty("frames").GetInt32());
        Assert.Equal(300, alias.GetProperty("exposure_seconds").GetDouble());
        Assert.Equal(300, alias.GetProperty("total_seconds").GetDouble());
        Assert.Equal(100, alias.GetProperty("gain").GetInt32());
        Assert.Equal(-10, alias.GetProperty("sensor_temp").GetInt32());
        Assert.Equal(3.0, alias.GetProperty("fwhm_arcsec").GetDouble());
        Assert.Equal(21.2, alias.GetProperty("sky_quality").GetDouble());
        Assert.Equal(5, alias.GetProperty("ambient_temp").GetDouble());

        Assert.Equal(4657, rows[1].GetProperty("astrobin_filter_id").GetInt32());
        AssertNull(rows[2], "astrobin_filter_id");
        Assert.Equal(120, rows[2].GetProperty("gain").GetInt32());
        AssertNull(rows[2], "sensor_temp");

        var luminance = rows[3];
        Assert.Equal(4660, luminance.GetProperty("astrobin_filter_id").GetInt32());
        Assert.Equal(2, luminance.GetProperty("frames").GetInt32());
        Assert.Equal(60, luminance.GetProperty("exposure_seconds").GetDouble());
        Assert.Equal(120, luminance.GetProperty("total_seconds").GetDouble());
        AssertNull(luminance, "gain");
    }

    [Fact]
    public async Task Export_OfListedNights_CoversOnlyThose()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (one, _) = await fixture.JsonAsync($"/api/v1/targets/{fixture.M31.Id}/export?sessions=2026-03-05,2026-01-01");
        var (none, _) = await fixture.JsonAsync($"/api/v1/targets/{fixture.M31.Id}/export?sessions=2026-01-01");

        Assert.Equal(new[] { "2026-03-05" }, Strings(one.GetProperty("dates")));
        Assert.Equal(1, one.GetProperty("rows").GetArrayLength());
        Assert.Equal(120, one.GetProperty("total_integration_seconds").GetDouble());
        Assert.Equal(1, one.GetProperty("equipment").GetArrayLength());

        Assert.Empty(none.GetProperty("rows").EnumerateArray());
        Assert.Empty(none.GetProperty("dates").EnumerateArray());
        Assert.Equal(0, none.GetProperty("total_integration_seconds").GetDouble());
        Assert.Equal("M 31", none.GetProperty("target_name").GetString());
    }

    // ---- the thumbnail -------------------------------------------------------------------

    [Fact]
    public async Task Thumbnail_IsTheMostRecentDatedFramesOne()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();
        fixture.Thumbnails.Add("thumbs/m31-old.jpg", 1);
        fixture.Thumbnails.Add("thumbs/m31-new.jpg", 2, 2);
        fixture.Thumbnails.Add("thumbs/m31-undated.jpg", 3);
        fixture.Thumbnails.Add("reference/m31.jpg", 4);

        var response = await fixture.GetAsync($"/api/v1/targets/{fixture.M31.Id}/thumbnail");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(new byte[] { 2, 2 }, await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Thumbnail_FallsBackToTheReferenceImage_AndIs404WhenNeitherCanBeRead()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        await fixture.AssertNotFoundAsync($"/api/v1/targets/{fixture.M31.Id}/thumbnail", "Thumbnail not found");
        Assert.Equal(new[] { "thumbs/m31-new.jpg", "reference/m31.jpg" }, fixture.Thumbnails.Asked);

        fixture.Thumbnails.Add("reference/m31.jpg", 4);
        var response = await fixture.GetAsync($"/api/v1/targets/{fixture.M31.Id}/thumbnail");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new byte[] { 4 }, await response.Content.ReadAsByteArrayAsync());
        await fixture.AssertNotFoundAsync($"/api/v1/targets/{fixture.Ngc7000.Id}/thumbnail", "Thumbnail not found");
    }

    // ---- search --------------------------------------------------------------------------

    [Fact]
    public async Task Search_IgnoresCaseSpacesAndHyphens_AndSaysWhichNameMatched()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (exact, _) = await fixture.JsonAsync("/api/v1/search?q=m31");
        var (common, _) = await fixture.JsonAsync("/api/v1/search?q=north%20america");
        var (catalog, _) = await fixture.JsonAsync("/api/v1/search?q=SH%202%20129");

        var hit = Assert.Single(exact.EnumerateArray());
        Assert.Equal(fixture.M31.Id.ToString("D"), hit.GetProperty("id").GetString());
        Assert.Equal("M 31", hit.GetProperty("name").GetString());
        Assert.Equal(new[] { "NGC 224", "Andromeda" }, Strings(hit.GetProperty("other_names")));
        Assert.Equal("M 31", hit.GetProperty("match").GetString());
        Assert.Equal(1.0, hit.GetProperty("score").GetDouble());

        hit = Assert.Single(common.EnumerateArray());
        Assert.Equal("NGC 7000", hit.GetProperty("name").GetString());
        Assert.Equal("North America Nebula", hit.GetProperty("match").GetString());
        Assert.Equal(0.9, hit.GetProperty("score").GetDouble());

        Assert.Equal("Sh2-129", Assert.Single(catalog.EnumerateArray()).GetProperty("name").GetString());
    }

    [Fact]
    public async Task Search_NeverOffersAnUnresolvedNameOrAMergedTarget()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (unresolved, text) = await fixture.JsonAsync("/api/v1/search?q=mystery");
        var (merged, _) = await fixture.JsonAsync("/api/v1/search?q=merged%20away");
        var (frameless, _) = await fixture.JsonAsync("/api/v1/search?q=empty");

        Assert.Empty(unresolved.EnumerateArray());
        Assert.DoesNotContain("obj:", text, StringComparison.Ordinal);
        Assert.Empty(merged.EnumerateArray());

        // A target with no frame yet is still a target, as it is on the web.
        Assert.Equal("Empty Field", Assert.Single(frameless.EnumerateArray()).GetProperty("name").GetString());
    }

    [Fact]
    public async Task Search_FallsBackToAFuzzyMatch_AndHonoursTheLimit()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        // "andromdea" is a substring of no name; against the alias "Andromeda" it shares 6 of 14
        // trigrams.
        var (fuzzy, _) = await fixture.JsonAsync("/api/v1/search?q=andromdea");
        var (limited, _) = await fixture.JsonAsync("/api/v1/search?q=n&limit=1");

        var hit = Assert.Single(fuzzy.EnumerateArray());
        Assert.Equal("M 31", hit.GetProperty("name").GetString());
        Assert.Equal("Andromeda", hit.GetProperty("match").GetString());
        Assert.Equal(6d / 14d, hit.GetProperty("score").GetDouble(), 9);

        // "M 31" (through NGC 224) and "NGC 7000" both start with it; the name breaks the tie.
        Assert.Equal("M 31", Assert.Single(limited.EnumerateArray()).GetProperty("name").GetString());
    }
}
