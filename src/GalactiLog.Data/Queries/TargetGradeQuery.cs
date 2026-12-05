using System.Globalization;
using GalactiLog.Core.Metrics;
using GalactiLog.Core.Settings;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GalactiLog.Data.Queries;

/// <summary>One LIGHT frame of a target with the verdict the Target detail page's frame table
/// gives it.</summary>
/// <param name="FilterUsed">The canonical filter name, or null when the frame carries none.</param>
/// <param name="ExposureSeconds">The stored exposure time, 0 when none is stored, which is how the
/// target totals count it.</param>
/// <param name="RowScore">Spec 12.4's row score, 0 to 100 where higher is better (the formula can
/// land a hair outside the range at the clamp), null when no selected axis could be graded.</param>
/// <param name="Band"><see cref="FrameQuality.BandForScore"/> of <paramref name="RowScore"/>, null
/// with it.</param>
public sealed record TargetFrameVerdict(
    Guid ImageId,
    DateOnly? SessionDate,
    string? FilterUsed,
    double ExposureSeconds,
    double? RowScore,
    QualityBand? Band);

/// <summary>
/// The row verdict of every LIGHT frame of one resolved target, night by night, composed exactly
/// as <see cref="SessionDetailQuery"/> composes it for the frame table and the Copy Frame List
/// dialog: each night's own (telescope, camera, filter) baselines over the night's canonical
/// names and modal eccentricity source, the library rig baselines from
/// <see cref="RigBaselinesCache"/>, <see cref="FrameGrading.RowScore"/> over the night's grade
/// axes, and <see cref="FrameQuality.BandForScore"/>.
/// </summary>
/// <remarks>
/// <para>
/// One round trip for the frames and the stored per-night axes of the whole target, rather than
/// one <see cref="SessionDetailQuery.Get"/> per night, because that query also builds the
/// insights, the ranges and the rig groups that nothing here reads. The grading is the same code:
/// <see cref="SessionDetailQuery.BuildGrading(IReadOnlyList{GradedFrame}, IReadOnlyDictionary{string, IReadOnlyDictionary{string, MetricBaseline}}, string?, RigBaselines)"/>.
/// </para>
/// <para>
/// A frame with no <c>session_date</c> is in no night, so the page can never show it and it is
/// ungraded here.
/// </para>
/// </remarks>
public sealed class TargetGradeQuery(
    DatabaseConnectionString connectionString,
    AliasMapCache aliases,
    RigBaselinesCache rigBaselines)
{
    // The rig baselines a session-baseline grade never reads: the row score under the session
    // baseline takes no rig deviation, so the library-wide scan behind the cache is skipped.
    private static readonly RigBaselines NoRig = new(
        new Dictionary<string, IReadOnlyDictionary<string, MetricBaseline>>(StringComparer.Ordinal), null);

    /// <summary>Every LIGHT frame of <paramref name="targetId"/>, or of the nights in
    /// <paramref name="nights"/> alone when it is given, with its verdict. Order is not
    /// meaningful.</summary>
    /// <param name="baseline">The page's "Compare to" baseline.</param>
    /// <param name="defaultAxes">The axes a night with no stored selection of its own grades by,
    /// the <c>grade_axes</c> display setting.</param>
    /// <param name="nights">Null for every night. A night is always graded over all its frames,
    /// whichever of them the caller then reads, because the baselines are the night's.</param>
    public IReadOnlyList<TargetFrameVerdict> Grade(
        Guid targetId,
        GradingBaseline baseline,
        GradeAxes defaultAxes,
        IReadOnlyCollection<DateOnly>? nights = null)
    {
        if (nights is { Count: 0 })
        {
            return [];
        }

        var map = aliases.Current;
        var (rows, storedAxes) = Read(targetId, nights, map);
        var rig = baseline == GradingBaseline.Rig ? rigBaselines.Current : NoRig;

        var verdicts = new List<TargetFrameVerdict>(rows.Count);
        foreach (var night in rows.GroupBy(row => row.SessionDate))
        {
            List<Row> frames = [.. night];
            if (night.Key is not { } date)
            {
                verdicts.AddRange(frames.Select(row => Verdict(row, null)));
                continue;
            }

            // SessionDetailQuery.Get's composition, line for line: one modal source per night,
            // the eccentricity of a frame outside it left out, then the night's baselines.
            EccentricitySources.TryGetModalSource(
                frames.Select(row => (row.EccentricitySource, row.Eccentricity)),
                out var modalSource);
            List<GradedFrame> graded = frames.ConvertAll(row => new GradedFrame(
                row.Telescope,
                row.Camera,
                row.FilterUsed,
                row.MedianHfr,
                row.Fwhm,
                EccentricitySources.IsPooled(row.EccentricitySource, row.Eccentricity, modalSource)
                    ? row.Eccentricity
                    : null,
                row.DetectedStars,
                row.AduMedian,
                row.GuidingRmsArcsec));
            var grading = SessionDetailQuery.BuildGrading(
                graded, FrameQuality.GroupBaselines(graded), modalSource, rig);

            var axes = storedAxes.TryGetValue(date, out var own) ? own : defaultAxes;
            for (var index = 0; index < frames.Count; index++)
            {
                verdicts.Add(Verdict(frames[index], grading[index].RowScore(baseline, axes)));
            }
        }

        return verdicts;

        static TargetFrameVerdict Verdict(Row row, double? score)
            => new(row.Id, row.SessionDate, row.FilterUsed, row.ExposureSeconds, score, FrameQuality.BandForScore(score));
    }

    // ponytail: one small record per LIGHT frame of one target, the same ceiling TargetDetailQuery
    // already holds for the same target.
    private (List<Row> Rows, Dictionary<DateOnly, GradeAxes> Axes) Read(
        Guid targetId,
        IReadOnlyCollection<DateOnly>? nights,
        Core.Aliases.AliasMap map)
    {
        using var context = new GalactiLogContext(GalactiLogContextOptions.Create(connectionString.Value));
        context.Database.OpenConnection();
        var connection = (SqliteConnection)context.Database.GetDbConnection();

        var parameters = new SqlParameters();
        var idParam = parameters.Add(targetId);

        // Spec 5.1's invariant yyyy-MM-dd string, bound as SessionDetailQuery binds it.
        var nightClause = nights is null
            ? ""
            : $" AND i.session_date IN ({string.Join(", ", nights.Distinct().Select(date => parameters.Add(date.ToString(SqlReaders.DateFormat, CultureInfo.InvariantCulture))))})";

        using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            SELECT i.id, i.session_date, i.filter_used, i.exposure_time, i.median_hfr, i.fwhm,
                   i.eccentricity, i.eccentricity_source, i.detected_stars, i.adu_median,
                   i.guiding_rms_arcsec, i.telescope, i.camera
            FROM images i
            WHERE i.{SqlFragments.LightFrameOnly}
              AND i.resolved_target_id = {idParam}{nightClause};

            SELECT session_date, axes FROM session_grade_axes WHERE target_id = {idParam};
            """;
        parameters.ApplyTo(command);

        var rows = new List<Row>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new Row(
                reader.GetGuid(0),
                SqlReaders.ReadDate(reader, 1),
                map.CanonicalFilter(SqlReaders.ReadText(reader, 2)),
                SqlReaders.ReadNullableDouble(reader, 3) ?? 0d,
                SqlReaders.ReadNullableDouble(reader, 4),
                SqlReaders.ReadNullableDouble(reader, 5),
                SqlReaders.ReadNullableDouble(reader, 6),
                SqlReaders.ReadText(reader, 7),
                SqlReaders.ReadNullableInt(reader, 8),
                SqlReaders.ReadNullableDouble(reader, 9),
                SqlReaders.ReadNullableDouble(reader, 10),
                map.CanonicalTelescope(SqlReaders.ReadText(reader, 11)),
                map.CanonicalCamera(SqlReaders.ReadText(reader, 12))));
        }

        // A stored value naming no axis parses to null, which reads as no row at all, as
        // SessionDetailQuery reads it.
        var axes = new Dictionary<DateOnly, GradeAxes>();
        if (reader.NextResult())
        {
            while (reader.Read())
            {
                if (SqlReaders.ReadDate(reader, 0) is { } date
                    && GradeAxesText.Parse(SqlReaders.ReadText(reader, 1)) is { } selected)
                {
                    axes[date] = selected;
                }
            }
        }

        return (rows, axes);
    }

    private sealed record Row(
        Guid Id,
        DateOnly? SessionDate,
        string? FilterUsed,
        double ExposureSeconds,
        double? MedianHfr,
        double? Fwhm,
        double? Eccentricity,
        string? EccentricitySource,
        int? DetectedStars,
        double? AduMedian,
        double? GuidingRmsArcsec,
        string? Telescope,
        string? Camera);
}
