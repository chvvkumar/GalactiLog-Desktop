using System.Text.Json;
using GalactiLog.Api.V1;
using Xunit;

namespace GalactiLog.Api.Tests;

// The field names of every model, pinned against the web application's
// backend/app/schemas/v1.py. They are the public contract: a property renamed in a V1 record
// renames a JSON field, and this is the test that says so. The expected lists are the web's
// field names in the web's order, copied by hand; they are not derived from the records.
// The few desktop additions are marked where they are appended.
public class V1ContractTests
{
    public static TheoryData<Type, string> Models => new()
    {
        { typeof(V1Position), "ra dec" },
        { typeof(V1TargetSummary), TargetSummary },
        { typeof(V1TargetPage), "items page page_size total totals_scope" },
        {
            typeof(V1TargetDetail),
            TargetSummary + " constellation v_mag surface_brightness distance_pc size_major size_minor position_angle " +
            "session_count filters_used avg_hfr avg_hfr_arcsec avg_fwhm_arcsec avg_eccentricity avg_guiding_rms_arcsec " +
            "avg_detected_stars catalog_description catalog_notes notes" +

            // A desktop addition the web does not have.
            " rig_totals" +
            // Desktop additions, deliberate: the usable integration by the app's frame grade.
            " usable_integration_seconds usable_frames usable_filter_totals usable_filter_frames"
        },

        // Desktop additions with no web counterpart: the per-rig split of a target's totals and
        // of a night (the latter MCP only).
        { typeof(V1RigTotal), "telescope camera filter integration_seconds frames" },
        { typeof(V1NightRig), "telescope camera integration_seconds frames targets" },
        { typeof(V1NightRigTarget), "target_id name integration_seconds frames" },
        { typeof(V1SessionSummary), "date frames integration_seconds filters equipment" },
        { typeof(V1SessionFilter), "filter frames integration_seconds exposure_seconds median_hfr median_eccentricity" },
        {
            typeof(V1SessionDetail),
            "target_name date frames integration_seconds equipment filters gain offset sensor_temp exposure_seconds " +
            "first_frame_time last_frame_time median_hfr hfr_arcsec fwhm_arcsec median_eccentricity median_detected_stars " +
            "median_guiding_rms_arcsec median_airmass median_ambient_temp median_humidity median_cloud_cover notes"
        },
        {
            typeof(V1Frame),
            "id capture_time session_date filter exposure_seconds telescope camera hfr hfr_stdev fwhm_arcsec eccentricity " +
            "eccentricity_source star_count guiding_rms_arcsec guiding_rms_ra_arcsec guiding_rms_dec_arcsec " +
            "guiding_rms_source adu_mean adu_median adu_stdev sky_quality gain sensor_temp focuser_position focuser_temp " +
            "altitude_deg airmass ambient_temp humidity cloud_cover " +
            // The desktop's own additions, not in the web's Frame: the frame's pointing.
            "ra_deg dec_deg rotator_position pier_side" +
            // Desktop additions, deliberate: the grade the app's frame table shows.
            " grade_band grade_score"
        },
        { typeof(V1FramePage), "items page page_size total" },
        { typeof(V1SearchHit), "id name other_names match score" },
        { typeof(V1Night), "date integration_seconds targets frames" },
        { typeof(V1StatsTotals), "targets frames integration_seconds nights" },
        { typeof(V1StatsSite), "latitude longitude bortle" },
        { typeof(V1EquipmentCount), "name frame_count integration_seconds" },
        { typeof(V1TopTarget), "name integration_seconds" },
        { typeof(V1StatsOverview), "totals top_targets filter_usage cameras telescopes site" },
        {
            typeof(V1MosaicSummary),
            "id name notes panel_count total_integration_seconds total_frames completion_pct first_session last_session"
        },
        {
            typeof(V1MosaicPanel),
            "panel_id target_id target_name panel_label sort_order position total_integration_seconds total_frames " +
            "filter_totals last_session_date"
        },
        { typeof(V1MosaicDetail), "id name notes total_integration_seconds total_frames available_filters panels" },
        {
            typeof(V1ExportRow),
            "date filter astrobin_filter_id frames exposure_seconds total_seconds gain sensor_temp fwhm_arcsec sky_quality " +
            "ambient_temp"
        },
        { typeof(V1ExportEquipment), "telescope camera" },
        { typeof(V1ExportCalibration), "darks flats bias" },
        { typeof(V1Export), "target_name catalog_id equipment dates rows calibration total_integration_seconds bortle" },
        {
            typeof(V1GuidingRig),
            "telescope session_count gated_session_count guided_hours rms_total_arcsec rms_ra_arcsec rms_dec_arcsec " +
            "rms_total_filtered_arcsec ra_dec_ratio settle_median_s exposure_ms_values"
        },
        { typeof(V1GuidingAltitudeBand), "telescope band session_count rms_total_arcsec rms_ra_arcsec rms_dec_arcsec" },
        { typeof(V1Guiding), "unmapped_session_count rigs altitude_bands" },
        {
            typeof(V1ScanStatus),
            "state running pending_rescan started_at completed_at discovered total completed failed percent message"
        },
        { typeof(V1ScanAccepted), "status" },
        { typeof(V1NotesUpdate), "notes" },
        { typeof(V1Status), "status" },
        { typeof(V1Error), "detail" },
    };

    private const string TargetSummary =
        "id name other_names catalog_id common_name position object_type total_integration_seconds total_frames " +
        "filter_totals equipment first_night last_night";

    [Theory]
    [MemberData(nameof(Models))]
    public void AModel_HasExactlyTheWebsFieldNames(Type model, string expected)
    {
        var names = ApiJson.Options.GetTypeInfo(model).Properties.Select(property => property.Name);

        Assert.Equal(expected.Split(' ').Order(StringComparer.Ordinal), names.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void EveryJsonModelInTheNamespace_IsPinnedHere()
    {
        // A model added to GalactiLog.Api.V1 without a row above would go out unchecked.
        var pinned = Models.Select(row => (Type)row[0]).ToHashSet();
        var declared = typeof(V1Position).Assembly.GetTypes()
            .Where(type => type is { Namespace: "GalactiLog.Api.V1", IsPublic: true } && type != typeof(V1Thumbnail));

        Assert.DoesNotContain(declared, type => !pinned.Contains(type));
    }

    [Fact]
    public void ANull_IsWritten_NotOmitted()
    {
        var json = JsonSerializer.Serialize(new V1Position(), ApiJson.Options);

        Assert.Equal("""{"ra":null,"dec":null}""", json);
    }

    [Fact]
    public void AListOrMapLeftUnset_IsWrittenEmpty_AsTheWebsDefaults()
    {
        var json = JsonSerializer.Serialize(
            new V1SessionSummary { Date = "2026-03-01", Frames = 4, IntegrationSeconds = 1200 }, ApiJson.Options);

        Assert.Equal("""{"date":"2026-03-01","frames":4,"integration_seconds":1200,"filters":[],"equipment":[]}""", json);
    }

    [Fact]
    public void ADerivedModel_WritesItsBaseFieldsToo()
    {
        var json = JsonSerializer.Serialize(
            new V1TargetDetail
            {
                Id = "x", Name = "M 31", Position = new V1Position(), TotalIntegrationSeconds = 1, TotalFrames = 1,
                Notes = "it's a galaxy <really>",
            },
            ApiJson.Options);
        using var document = JsonDocument.Parse(json);

        Assert.Equal("M 31", document.RootElement.GetProperty("name").GetString());
        Assert.Equal(0, document.RootElement.GetProperty("session_count").GetInt32());
        Assert.Contains("it's a galaxy <really>", json, StringComparison.Ordinal);
    }

    [Fact]
    public void ANotesBody_ReadsTheWebsShape_AndIgnoresWhatItDoesNotKnow()
    {
        Assert.Equal("clear", JsonSerializer.Deserialize<V1NotesUpdate>("""{"notes":"clear","extra":1}""", ApiJson.Options)!.Notes);
        Assert.Null(JsonSerializer.Deserialize<V1NotesUpdate>("{}", ApiJson.Options)!.Notes);
        Assert.Null(JsonSerializer.Deserialize<V1NotesUpdate>("""{"notes":null}""", ApiJson.Options)!.Notes);
    }

    [Fact]
    public void TheSharedOptions_AreReadOnly()
        => Assert.True(ApiJson.Options.IsReadOnly);
}
