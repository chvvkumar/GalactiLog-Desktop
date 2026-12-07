using System.Text.Json;
using GalactiLog.Core.Settings;
using GalactiLog.Data.Entities;
using Xunit;

namespace GalactiLog.Api.Tests;

// The application's frame grade through HTTP: grade_band and grade_score on every frame, and the
// usable integration on the target. The figures are the ones the Target detail page computes;
// TargetGradeQueryTests in the Data tests pins that equivalence frame by frame, so these cases
// pin what the API makes of it.
public class TargetGradeTests
{
    private static readonly DateOnly Night = new(2026, 6, 1);

    // Ten Ha frames on one night with a spread on every axis, the last of them (capture order)
    // with a normal HFR and eccentricity but a tenth of the stars: under every axis it falls in
    // the reject band, under HFR alone it is unremarkable. Two OIII frames are too few to grade.
    private static Target SeedGraded(TargetsApiFixture fixture)
    {
        var target = Data.Tests.LibrarySeeder.AddTarget(fixture.ConnectionString, "Graded Nebula");
        var start = Night.ToDateTime(new TimeOnly(21, 0));
        for (var index = 0; index < 10; index++)
        {
            var i = index;
            var bad = i == 9;
            fixture.AddFrame(target, Night, frame =>
            {
                Rig(frame);
                frame.CaptureDate = start.AddMinutes(i);
                frame.FilterUsed = "H-alpha";
                frame.ExposureTime = 300;
                frame.MedianHfr = bad ? 2.45 : 2.0 + (0.1 * i);
                frame.Eccentricity = bad ? 0.345 : 0.30 + (0.01 * i);
                frame.EccentricitySource = "header";
                frame.DetectedStars = bad ? 100 : 900 + (10 * i);
            });
        }

        for (var index = 0; index < 2; index++)
        {
            var i = index;
            fixture.AddFrame(target, Night, frame =>
            {
                Rig(frame);
                frame.CaptureDate = start.AddMinutes(30 + i);
                frame.FilterUsed = "OIII";
                frame.ExposureTime = 120;
                frame.MedianHfr = 2.2;
                frame.DetectedStars = 800;
            });
        }

        return target;
    }

    private static void Rig(Image frame)
    {
        frame.Telescope = "RC8 f/8";
        frame.Camera = "ASI2600MM";
    }

    private static JsonElement[] Items(JsonElement page) => [.. page.GetProperty("items").EnumerateArray()];

    private static string? Band(JsonElement frame) => frame.GetProperty("grade_band").GetString();

    [Fact]
    public async Task Frames_CarryTheAppsBandAndScore_NullWhenUngraded()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();
        var target = SeedGraded(fixture);

        var (page, _) = await fixture.JsonAsync($"/api/v1/targets/{target.Id}/frames?page_size=100");
        var frames = Items(page);

        Assert.Equal(12, frames.Length);
        var ha = frames[..10];
        Assert.All(ha[..9], frame =>
        {
            Assert.Contains(Band(frame), new[] { "better", "neutral", "watch" });
            var score = frame.GetProperty("grade_score").GetDouble();
            Assert.InRange(score, 30, 100);
        });
        Assert.Equal("reject", Band(ha[9]));
        Assert.InRange(ha[9].GetProperty("grade_score").GetDouble(), 0, 30);

        Assert.All(frames[10..], frame =>
        {
            Assert.Equal(JsonValueKind.Null, frame.GetProperty("grade_band").ValueKind);
            Assert.Equal(JsonValueKind.Null, frame.GetProperty("grade_score").ValueKind);
        });
    }

    [Fact]
    public async Task Frames_OnALaterPage_AreGradedAgainstTheirWholeNight()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();
        var target = SeedGraded(fixture);

        var (all, _) = await fixture.JsonAsync($"/api/v1/targets/{target.Id}/frames?page_size=100");
        var (second, _) = await fixture.JsonAsync($"/api/v1/targets/{target.Id}/frames?page=2&page_size=5");

        var expected = Items(all)[5..10];
        var actual = Items(second);
        Assert.Equal(5, actual.Length);
        for (var index = 0; index < 5; index++)
        {
            Assert.Equal(expected[index].GetProperty("id").GetString(), actual[index].GetProperty("id").GetString());
            Assert.Equal(Band(expected[index]), Band(actual[index]));
            Assert.Equal(
                expected[index].GetProperty("grade_score").GetDouble(),
                actual[index].GetProperty("grade_score").GetDouble());
        }

        Assert.Equal("reject", Band(actual[4]));
    }

    [Fact]
    public async Task Target_UsableIntegration_LeavesOutRejects_CountsUngraded_KeepsRawTotals()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();
        var target = SeedGraded(fixture);

        var (detail, _) = await fixture.JsonAsync($"/api/v1/targets/{target.Id}");

        Assert.Equal(12, detail.GetProperty("total_frames").GetInt32());
        Assert.Equal(3240, detail.GetProperty("total_integration_seconds").GetDouble());
        Assert.Equal(3000, detail.GetProperty("filter_totals").GetProperty("Ha").GetDouble());
        Assert.Equal(240, detail.GetProperty("filter_totals").GetProperty("OIII").GetDouble());

        Assert.Equal(11, detail.GetProperty("usable_frames").GetInt32());
        Assert.Equal(2940, detail.GetProperty("usable_integration_seconds").GetDouble());
        Assert.Equal(2700, detail.GetProperty("usable_filter_totals").GetProperty("Ha").GetDouble());
        Assert.Equal(240, detail.GetProperty("usable_filter_totals").GetProperty("OIII").GetDouble());
        Assert.Equal(9, detail.GetProperty("usable_filter_frames").GetProperty("Ha").GetInt32());
        Assert.Equal(2, detail.GetProperty("usable_filter_frames").GetProperty("OIII").GetInt32());
    }

    [Fact]
    public async Task Target_WithNothingGraded_IsUsableInFull_UnderTheRawKeys()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (detail, _) = await fixture.JsonAsync($"/api/v1/targets/{fixture.M31.Id}");

        Assert.Equal(6, detail.GetProperty("usable_frames").GetInt32());
        Assert.Equal(900, detail.GetProperty("usable_integration_seconds").GetDouble());
        var seconds = detail.GetProperty("usable_filter_totals");
        Assert.Equal(3, seconds.EnumerateObject().Count());
        Assert.Equal(600, seconds.GetProperty("Ha").GetDouble());
        Assert.Equal(120, seconds.GetProperty("OIII").GetDouble());
        Assert.Equal(180, seconds.GetProperty("L").GetDouble());
        Assert.Equal(2, detail.GetProperty("usable_filter_frames").GetProperty("Ha").GetInt32());
        Assert.Equal(3, detail.GetProperty("usable_filter_frames").GetProperty("L").GetInt32());

        var (frames, _) = await fixture.JsonAsync($"/api/v1/targets/{fixture.M31.Id}/frames");
        Assert.All(Items(frames), frame => Assert.Equal(JsonValueKind.Null, frame.GetProperty("grade_band").ValueKind));
    }

    [Fact]
    public async Task TheGrade_FollowsTheUsersDefaultGradeAxes()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();
        var target = SeedGraded(fixture);

        // Grade by HFR alone, as the user can choose on the Target detail page: the frame that
        // is bad only on stars is no longer rejected.
        fixture.Settings.SaveDisplay(fixture.Settings.GetDisplay() with
        {
            TargetPage = fixture.Settings.GetDisplay().TargetPage with { GradeAxes = "hfr" },
        });

        var (page, _) = await fixture.JsonAsync($"/api/v1/targets/{target.Id}/frames?page_size=100");
        var (detail, _) = await fixture.JsonAsync($"/api/v1/targets/{target.Id}");

        var frames = Items(page);
        Assert.Equal("neutral", Band(frames[9]));

        // Whatever HFR alone rejects instead (the softest frames of the spread), the target's
        // usable count follows the same verdicts.
        var rejects = frames.Count(frame => Band(frame) == "reject");
        Assert.Equal(12 - rejects, detail.GetProperty("usable_frames").GetInt32());
    }
}
