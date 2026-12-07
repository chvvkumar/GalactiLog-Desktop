using System.Text.Json;
using GalactiLog.Api.Services;
using GalactiLog.Core.Settings;
using GalactiLog.Data;
using GalactiLog.Data.Tests;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace GalactiLog.Api.Tests;

// The per-rig figures the desktop adds to the web's: a target's integration split by telescope,
// camera and filter, its frames kept to one rig, and what each rig captured on a night. Over
// the real queries and a real database, so the folding of stored spellings through the alias map
// and the frame selection are the application's own.
public class RigBreakdownTests
{
    // ---- get_target's rig_totals ----------------------------------------------------------

    [Fact]
    public async Task Detail_SplitsTheTotalsByCanonicalTelescopeCameraAndFilter_MostIntegrationFirst()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (detail, _) = await fixture.JsonAsync($"/api/v1/targets/{fixture.M31.Id}");
        var rows = detail.GetProperty("rig_totals").EnumerateArray().ToList();

        // "RC8 f/8" folds to RC8 and "H-alpha" to Ha, so the two Ha frames are one row. The DARK
        // frame is no part of it.
        Assert.Equal(
            new[] { "RC8|ASI2600MM|Ha|600|2", "FRA600|ASI294MC|L|180|3", "RC8|ASI2600MM|OIII|120|1" },
            rows.Select(Row));
        Assert.Equal(detail.GetProperty("total_integration_seconds").GetDouble(), rows.Sum(row => row.GetProperty("integration_seconds").GetDouble()));
        Assert.Equal(detail.GetProperty("total_frames").GetInt32(), rows.Sum(row => row.GetProperty("frames").GetInt32()));
    }

    [Fact]
    public async Task Detail_AFrameThatRecordsNoEquipmentOrFilter_IsInARowWithNulls()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();

        var (detail, _) = await fixture.JsonAsync($"/api/v1/targets/{fixture.Sh2129.Id}");
        var row = Assert.Single(detail.GetProperty("rig_totals").EnumerateArray());

        Assert.Equal(JsonValueKind.Null, row.GetProperty("telescope").ValueKind);
        Assert.Equal(JsonValueKind.Null, row.GetProperty("camera").ValueKind);
        Assert.Equal(JsonValueKind.Null, row.GetProperty("filter").ValueKind);
        Assert.Equal(1200, row.GetProperty("integration_seconds").GetDouble());
        Assert.Equal(4, row.GetProperty("frames").GetInt32());
    }

    [Fact]
    public async Task Detail_KeepsTwoRigsOnOneTargetApart_TheCaseTheSplitIsFor()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();
        fixture.Settings.SaveEquipment(new EquipmentSettings
        {
            Telescopes = new() { ["SQA55"] = new() { Aliases = ["Askar SQA55"] } },
            Cameras = new() { ["ZWO ASI2600MM Pro"] = new() { Aliases = ["ZWO ASI2600MM"] } },
        });
        var target = LibrarySeeder.AddTarget(fixture.ConnectionString, "IC 1396");
        foreach (var filter in new[] { "L", "L", "R", "G", "B" })
        {
            fixture.AddFrame(target, TargetsApiFixture.FirstNight, frame =>
            {
                frame.Telescope = "Askar SQA55";
                frame.Camera = "ZWO ASI2600MM";
                frame.FilterUsed = filter;
                frame.ExposureTime = 180;
            });
        }

        for (var index = 0; index < 4; index++)
        {
            fixture.AddFrame(target, TargetsApiFixture.SecondNight, frame =>
            {
                frame.Telescope = "Dwarf III";
                frame.Camera = "Dwarf III";
                frame.FilterUsed = "Astro";
                frame.ExposureTime = 60;
            });
        }

        var (detail, _) = await fixture.JsonAsync($"/api/v1/targets/{target.Id}");

        Assert.Equal(
            new[]
            {
                "SQA55|ZWO ASI2600MM Pro|L|360|2", "Dwarf III|Dwarf III|Astro|240|4", "SQA55|ZWO ASI2600MM Pro|B|180|1",
                "SQA55|ZWO ASI2600MM Pro|G|180|1", "SQA55|ZWO ASI2600MM Pro|R|180|1",
            },
            detail.GetProperty("rig_totals").EnumerateArray().Select(Row));
    }

    // ---- list_frames' rig filter -----------------------------------------------------------

    [Theory]
    [InlineData("RC8", null, 3)]
    [InlineData("rc8", null, 3)]
    [InlineData("RC8 f/8", null, 3)]
    [InlineData(null, "asi294mc", 3)]
    [InlineData("FRA600", "ASI294MC", 3)]
    [InlineData("RC8", "ASI294MC", 0)]
    [InlineData("Dwarf III", null, 0)]
    [InlineData("RC", null, 0)]
    [InlineData("  ", null, 6)]
    public async Task Frames_KeepOnlyTheChosenRig_MatchedOnItsCanonicalNameIgnoringCase(
        string? telescope, string? camera, int expected)
    {
        await using var fixture = await TargetsApiFixture.StartAsync();
        using var targets = Service(fixture);

        var page = await targets.ListFramesAsync(fixture.M31.Id, 1, 100, NightRange.All, new FrameRigFilter(telescope, camera), default);

        Assert.Equal(expected, page.Total);
        Assert.Equal(expected, page.Items.Count);
    }

    [Fact]
    public async Task Frames_WithARigAndANightWindow_KeepTheFramesThatMatchBoth()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();
        using var targets = Service(fixture);
        var all = await targets.ListFramesAsync(fixture.M31.Id, 1, 100, NightRange.All, default);
        var rc8 = (await targets.ListFramesAsync(fixture.M31.Id, 1, 100, NightRange.All, new FrameRigFilter("RC8"), default))
            .Items.Select(frame => frame.Id).ToHashSet();
        var nights = all.Items.Select(frame => DateOnly.Parse(frame.SessionDate!)).Distinct().ToList();
        Assert.True(nights.Count > 1, "the fixture should span more than one night");

        foreach (var night in nights)
        {
            var window = new NightRange(night, night);
            var inWindow = (await targets.ListFramesAsync(fixture.M31.Id, 1, 100, window, default)).Items.Select(frame => frame.Id);
            var both = await targets.ListFramesAsync(fixture.M31.Id, 1, 100, window, new FrameRigFilter("RC8"), default);

            var expected = inWindow.Where(rc8.Contains).ToList();
            Assert.Equal(expected, both.Items.Select(frame => frame.Id));
            Assert.Equal(expected.Count, both.Total);
        }
    }

    [Fact]
    public async Task Frames_OfOneRig_PageAndCountTheKeptFramesOnly_InCaptureOrder()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();
        using var targets = Service(fixture);

        var first = await targets.ListFramesAsync(fixture.M31.Id, 1, 2, NightRange.All, new FrameRigFilter("RC8"), default);
        var second = await targets.ListFramesAsync(fixture.M31.Id, 2, 2, NightRange.All, new FrameRigFilter("RC8"), default);

        Assert.Equal(3, first.Total);
        Assert.Equal(3, second.Total);
        Assert.Equal(
            fixture.M31Frames.Take(3).Select(frame => frame.Id.ToString("D")),
            first.Items.Concat(second.Items).Select(frame => frame.Id));
        Assert.All(first.Items.Concat(second.Items), frame => Assert.Equal("RC8 f/8", frame.Telescope));
    }

    [Fact]
    public async Task Frames_OfOneRig_StillRefuseATargetThatIsNotThere()
    {
        await using var fixture = await TargetsApiFixture.StartAsync();
        using var targets = Service(fixture);

        var refused = await Assert.ThrowsAsync<ApiException>(
            () => targets.ListFramesAsync(fixture.MergedAway.Id, 1, 10, NightRange.All, new FrameRigFilter("RC8"), default));

        Assert.Equal("Target not found", refused.Message);
    }

    // ---- list_nights' rigs_by_night -------------------------------------------------------

    [Fact]
    public async Task NightRigs_SplitEachNightByRigThenTarget_AndSumToTheNight()
    {
        await using var host = await LibraryTestHost.StartAsync();
        host.Settings.SaveEquipment(new EquipmentSettings
        {
            Telescopes = new() { ["SQA55"] = new() { Aliases = ["Askar SQA55"] } },
        });
        var m31 = host.AddTarget("M 31");
        var m33 = host.AddTarget("M 33");
        var night = new DateOnly(2026, 3, 14);

        // Two spellings of one telescope, one rig.
        host.AddFrames(2, m31.Id, night, Sqa("SQA55"));
        host.AddFrames(1, m31.Id, night, Sqa("Askar SQA55"));
        host.AddFrames(1, m33.Id, night, Sqa("SQA55"));

        // A second rig, with a frame that matched no target and a dark that is no night's work.
        host.AddFrames(2, m33.Id, night, Dwarf);
        host.AddFrames(1, null, night, image =>
        {
            Dwarf(image);
            image.RawHeaders = LibrarySeeder.RawHeadersWithObject("Mystery Blob");
        });
        host.AddFrames(3, m31.Id, night, image =>
        {
            Dwarf(image);
            image.ImageType = "DARK";
        });

        // Another night, not asked for.
        host.AddFrames(1, m31.Id, night.AddDays(1), Dwarf);

        using var library = new LibraryApi(new DatabaseConnectionString(host.ConnectionString), host.Settings, TimeProvider.System);
        var rigs = await library.ListNightRigsAsync([night, new DateOnly(2026, 1, 1)], default);
        var nights = await library.ListNightsBetweenAsync(night, night, default);

        // A night with no frame has no key.
        var only = Assert.Single(rigs);
        Assert.Equal("2026-03-14", only.Key);

        var sqa = only.Value[0];
        Assert.Equal(("SQA55", "ASI2600MM"), (sqa.Telescope, sqa.Camera));
        Assert.Equal(1200, sqa.IntegrationSeconds);
        Assert.Equal(4, sqa.Frames);
        Assert.Equal(
            new[] { $"{m31.Id:D}|M 31|900|3", $"{m33.Id:D}|M 33|300|1" },
            sqa.Targets.Select(target => $"{target.TargetId}|{target.Name}|{target.IntegrationSeconds}|{target.Frames}"));

        var dwarf = only.Value[1];
        Assert.Equal(("Dwarf III", "Dwarf III"), (dwarf.Telescope, dwarf.Camera));
        Assert.Equal(180, dwarf.IntegrationSeconds);
        Assert.Equal(3, dwarf.Frames);
        Assert.Equal(
            new[] { $"{m33.Id:D}|M 33|120|2", "|Mystery Blob|60|1" },
            dwarf.Targets.Select(target => $"{target.TargetId}|{target.Name}|{target.IntegrationSeconds}|{target.Frames}"));

        var whole = Assert.Single(nights);
        Assert.Equal(whole.IntegrationSeconds, only.Value.Sum(rig => rig.IntegrationSeconds));
        Assert.Equal(whole.Frames, only.Value.Sum(rig => rig.Frames));
    }

    [Fact]
    public async Task NightRigs_OfNoNights_IsEmpty()
    {
        await using var host = await LibraryTestHost.StartAsync();
        using var library = new LibraryApi(new DatabaseConnectionString(host.ConnectionString), host.Settings, TimeProvider.System);

        Assert.Empty(await library.ListNightRigsAsync([], default));
    }

    private static Action<GalactiLog.Data.Entities.Image> Sqa(string telescope) => image =>
    {
        image.Telescope = telescope;
        image.Camera = "ASI2600MM";
    };

    private static void Dwarf(GalactiLog.Data.Entities.Image image)
    {
        image.Telescope = "Dwarf III";
        image.Camera = "Dwarf III";
        image.ExposureTime = 60;
    }

    private static TargetsApi Service(TargetsApiFixture fixture)
        => new(
            new DatabaseConnectionString(fixture.ConnectionString),
            fixture.Settings,
            fixture.Thumbnails,
            NullLogger<TargetsApi>.Instance);

    private static string Row(JsonElement row)
        => string.Join(
            '|',
            row.GetProperty("telescope").GetString(),
            row.GetProperty("camera").GetString(),
            row.GetProperty("filter").GetString(),
            row.GetProperty("integration_seconds").GetDouble(),
            row.GetProperty("frames").GetInt32());
}
