using System.Text.Json;
using GalactiLog.Core.Phd2;
using GalactiLog.Data.Entities;
using Xunit;

namespace GalactiLog.Api.Tests;

// GET /api/v1/guiding over a real library database: the Statistics page's guiding figures as the
// web's public model. The figures themselves are GuidingStatsQueryTests' subject; what is pinned
// here is the shape, the names and the three band labels.
public class LibraryGuidingTests
{
    private static async Task<LibraryTestHost> SeededAsync()
    {
        var host = await LibraryTestHost.StartAsync();
        var logId = Guid.NewGuid();
        using (var context = host.OpenContext(tracking: true))
        {
            context.Phd2Logs.Add(new Phd2Log
            {
                Id = logId,
                FilePath = @"C:\Astro\guide\PHD2_GuideLog_0001.txt",
                FileSize = 1024,
                FileMtime = 1_700_000_000d,
                ParseStatus = "ok",
                RunCount = 1,
                SessionCount = 4,
                CalibrationCount = 0,
                ParsedAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            });

            // Low in the sky, over the 100-frame gate.
            context.Phd2Sessions.Add(Session(logId, 0, "RC8 rig", frames: 200, seconds: 3600, altitude: 25, settle: 3.0, exposureMs: 2000));

            // Under the gate: counted, and in no RMS figure.
            context.Phd2Sessions.Add(Session(logId, 1, "RC8 rig", frames: 50, seconds: 1800, altitude: 45, settle: null, exposureMs: null));

            // Exactly 60 degrees is the top band.
            context.Phd2Sessions.Add(Session(logId, 2, "RC8 rig", frames: 200, seconds: 3600, altitude: 60, settle: null, exposureMs: 2000));

            // A profile mapped to no rig.
            context.Phd2Sessions.Add(Session(logId, 3, "Travel rig", frames: 300, seconds: 7200, altitude: 70, settle: 2.0, exposureMs: 1000));
            context.SaveChanges();
        }

        host.Settings.MutateGeneral(general => general with
        {
            Phd2ProfileMap = Phd2Profiles.ToJson(Phd2Profiles.SetTelescope(general.Phd2ProfileMap, "RC8 rig", "RC8")),
        });
        return host;
    }

    private static Phd2Session Session(Guid logId, int index, string profile, int frames, double seconds, double altitude, double? settle, double? exposureMs)
        => new()
        {
            Id = Guid.NewGuid(),
            LogId = logId,
            RunIndex = 0,
            SectionIndex = index,
            StartedAtLocal = new DateTime(2026, 1, 1, 22, 0, 0, DateTimeKind.Unspecified).AddHours(index),
            StartedAtUtc = new DateTime(2026, 1, 2, 3, 0, 0, DateTimeKind.Utc).AddHours(index),
            SessionDate = new DateOnly(2026, 1, 1),
            DurationS = seconds,
            FrameCount = frames,
            EquipmentProfile = profile,
            AltDeg = altitude,
            SettleMedianS = settle,
            ExposureMs = exposureMs,
            RmsRaArcsec = 0.5,
            RmsDecArcsec = 0.4,
            RmsTotalArcsec = 0.64,
            RmsTotalFilteredArcsec = 0.6,
        };

    [Fact]
    public async Task ALibraryWithNoGuideLogs_AnswersZeroAndTwoEmptyLists()
    {
        await using var host = await LibraryTestHost.StartAsync();

        Assert.Equal(
            """{"unmapped_session_count":0,"rigs":[],"altitude_bands":[]}""",
            await host.BodyAsync("/api/v1/guiding"));
    }

    [Fact]
    public async Task Rigs_CarryTheWebsElevenFields_ForMappedProfilesOnly()
    {
        await using var host = await SeededAsync();

        var guiding = await host.JsonAsync("/api/v1/guiding");
        var rig = Assert.Single(guiding.GetProperty("rigs").EnumerateArray());

        Assert.Equal(1, guiding.GetProperty("unmapped_session_count").GetInt32());
        Assert.Equal(
            [
                "telescope", "session_count", "gated_session_count", "guided_hours", "rms_total_arcsec", "rms_ra_arcsec",
                "rms_dec_arcsec", "rms_total_filtered_arcsec", "ra_dec_ratio", "settle_median_s", "exposure_ms_values",
            ],
            JsonAssert.Names(rig));
        Assert.Equal("RC8", rig.GetProperty("telescope").GetString());
        Assert.Equal(3, rig.GetProperty("session_count").GetInt32());
        Assert.Equal(1, rig.GetProperty("gated_session_count").GetInt32());
        Assert.Equal(2.5, rig.GetProperty("guided_hours").GetDouble());
        Assert.Equal(0.64, rig.GetProperty("rms_total_arcsec").GetDouble(), 6);
        Assert.Equal(0.5, rig.GetProperty("rms_ra_arcsec").GetDouble(), 6);
        Assert.Equal(0.4, rig.GetProperty("rms_dec_arcsec").GetDouble(), 6);
        Assert.Equal(0.6, rig.GetProperty("rms_total_filtered_arcsec").GetDouble(), 6);
        Assert.Equal(0.8, rig.GetProperty("ra_dec_ratio").GetDouble(), 6);
        Assert.Equal(3.0, rig.GetProperty("settle_median_s").GetDouble());
        Assert.Equal("[2000]", rig.GetProperty("exposure_ms_values").GetRawText());
    }

    [Fact]
    public async Task AltitudeBands_UseTheWebsThreeLabels_InBandOrder_AndAGatedBandHasNullRms()
    {
        await using var host = await SeededAsync();

        var bands = (await host.JsonAsync("/api/v1/guiding")).GetProperty("altitude_bands");

        Assert.Equal(new[] { "<30", "30-60", ">60" }, bands.EnumerateArray().Select(band => band.GetProperty("band").GetString()));
        Assert.All(bands.EnumerateArray(), band =>
        {
            Assert.Equal(
                ["telescope", "band", "session_count", "rms_total_arcsec", "rms_ra_arcsec", "rms_dec_arcsec"],
                JsonAssert.Names(band));
            Assert.Equal("RC8", band.GetProperty("telescope").GetString());
            Assert.Equal(1, band.GetProperty("session_count").GetInt32());
        });
        Assert.Equal(0.64, bands[0].GetProperty("rms_total_arcsec").GetDouble(), 6);
        Assert.Equal(JsonValueKind.Null, bands[1].GetProperty("rms_total_arcsec").ValueKind);
        Assert.Equal(JsonValueKind.Null, bands[1].GetProperty("rms_ra_arcsec").ValueKind);
        Assert.Equal(JsonValueKind.Null, bands[1].GetProperty("rms_dec_arcsec").ValueKind);
        Assert.Equal(0.4, bands[2].GetProperty("rms_dec_arcsec").GetDouble(), 6);
    }
}
