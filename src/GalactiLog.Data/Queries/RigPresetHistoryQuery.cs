using GalactiLog.Core.Aliases;
using GalactiLog.Core.Metrics;
using GalactiLog.Core.Wbpp;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GalactiLog.Data.Queries;

/// <summary>One rig the library holds LIGHT frames for, as the export page's rig key spells it.</summary>
/// <param name="Label">The canonical <c>"{telescope} / {camera}"</c> label with "Unknown" for a
/// missing half, the spelling <c>SessionDetailQuery</c> gives <c>FrameRow.Rig</c> and the key
/// <c>wbpp_quality_by_rig</c> and <c>wbpp_quality_presets_by_rig</c> are stored under.</param>
/// <param name="Telescope">The canonical telescope, null when the frames carry none.</param>
/// <param name="Camera">The canonical camera, null when the frames carry none.</param>
/// <param name="Frames">LIGHT frames of the rig over the whole library.</param>
public sealed record LibraryRig(string Label, string? Telescope, string? Camera, int Frames);

/// <summary>
/// The whole-library history behind the WBPP quality chips' quick-fill presets: for one rig, per
/// filter and per lower-is-better metric (HFR, eccentricity, FWHM, guiding RMS), the median, the raw
/// MAD, the count of values and the count of distinct imaging nights they came from. Also lists the
/// rigs the library holds, for the Settings screen's rig picker.
/// </summary>
/// <remarks>
/// <para>
/// A rig is the canonical (telescope, camera) pair, folded through <see cref="AliasMapCache"/> exactly
/// as <see cref="RigBaselinesCache"/> folds it, compared without regard to case; a null half matches
/// frames that carry none. The history covers the whole library, never the export selection, which is
/// what keeps a preset independent of the frames under judgment.
/// </para>
/// <para>
/// A night is <c>images.session_date</c>, the column every session, calendar and night query of the
/// application groups by, so a night here is a night there (it already follows the observer's
/// imaging-night rule, midnight spanning included). A value counts towards a night only if the
/// frame has a readable session date.
/// </para>
/// <para>
/// Eccentricity pools only the library's modal <c>eccentricity_source</c> (spec 7.2), taken over all
/// LIGHT frames of the library as <see cref="RigBaselinesCache"/> takes it. A non-positive HFR is an
/// absent HFR. Rows come back for every (filter, metric) with at least one value; the 50 frame and 3
/// night gate is <see cref="QualityPresets.Qualifies"/>'s, so the caller sees counts that fail it.
/// </para>
/// </remarks>
public sealed class RigPresetHistoryQuery(DatabaseConnectionString connectionString, AliasMapCache aliases)
{
    /// <summary>The history rows of one rig for the given canonical filters, ordered by filter
    /// (case-insensitively, a null filter first) then by metric. A null entry in
    /// <paramref name="filters"/> selects frames with no filter. No filters, or a rig with no frame,
    /// gives an empty list.</summary>
    public IReadOnlyList<FilterHistory> Read(
        string? telescope,
        string? camera,
        IReadOnlyCollection<string?> filters)
    {
        ArgumentNullException.ThrowIfNull(filters);
        if (filters.Count == 0)
        {
            return [];
        }

        var wanted = new HashSet<string?>(filters, NullableIgnoreCase.Instance);
        return ReadCore(telescope, camera, wanted.Contains);
    }

    /// <summary>The history rows of one rig over every filter it has frames for (a null filter
    /// included), in <see cref="Read"/>'s order. For the Settings screen, which has no export
    /// selection to narrow the filters by. A rig with no frame gives an empty list.</summary>
    public IReadOnlyList<FilterHistory> ReadAllFilters(string? telescope, string? camera)
        => ReadCore(telescope, camera, _ => true);

    private List<FilterHistory> ReadCore(string? telescope, string? camera, Func<string?, bool> includeFilter)
    {
        var rows = ReadLightRows(aliases.Current);

        EccentricitySources.TryGetModalSource(
            rows.Select(row => (row.EccentricitySource, row.Eccentricity)),
            out var modalSource);

        var buckets = new Dictionary<(string? Filter, WbppMetric Metric), Bucket>(BucketComparer.Instance);
        foreach (var row in rows)
        {
            if (!NullableIgnoreCase.Instance.Equals(row.Telescope, telescope)
                || !NullableIgnoreCase.Instance.Equals(row.Camera, camera)
                || !includeFilter(row.Filter))
            {
                continue;
            }

            Add(buckets, row, WbppMetric.Hfr, row.Hfr is > 0 ? row.Hfr : null);
            Add(buckets, row, WbppMetric.Fwhm, row.Fwhm);
            Add(buckets, row, WbppMetric.Rms, row.Rms);
            Add(
                buckets,
                row,
                WbppMetric.Ecc,
                EccentricitySources.IsPooled(row.EccentricitySource, row.Eccentricity, modalSource) ? row.Eccentricity : null);
        }

        return
        [
            .. buckets
                .OrderBy(entry => entry.Key.Filter, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.Key.Metric)
                .Select(entry => new FilterHistory(
                    entry.Key.Filter,
                    entry.Key.Metric,
                    Statistics.Median(entry.Value.Values)!.Value,
                    Statistics.Mad(entry.Value.Values.Select(value => (double?)value))!.Value,
                    entry.Value.Values.Count,
                    entry.Value.Nights.Count)),
        ];
    }

    /// <summary>Every (telescope, camera) rig that has LIGHT frames, canonical and merged across
    /// alias spellings, most frames first, ties by label.</summary>
    public IReadOnlyList<LibraryRig> ListRigs()
    {
        var map = aliases.Current;

        using var context = new GalactiLogContext(GalactiLogContextOptions.Create(connectionString.Value));
        context.Database.OpenConnection();
        var connection = (SqliteConnection)context.Database.GetDbConnection();

        using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            SELECT i.telescope, i.camera, count(*)
            FROM images i
            WHERE i.{SqlFragments.LightFrameOnly}
            GROUP BY i.telescope, i.camera;
            """;

        var rigs = new Dictionary<(string? Telescope, string? Camera), int>(RigComparer.Instance);
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var key = (
                    map.CanonicalTelescope(SqlReaders.ReadText(reader, 0)),
                    map.CanonicalCamera(SqlReaders.ReadText(reader, 1)));
                rigs[key] = rigs.GetValueOrDefault(key) + SqlReaders.ReadInt(reader, 2);
            }
        }

        return
        [
            .. rigs
                .Select(rig => new LibraryRig(
                    $"{rig.Key.Telescope ?? "Unknown"} / {rig.Key.Camera ?? "Unknown"}",
                    rig.Key.Telescope,
                    rig.Key.Camera,
                    rig.Value))
                .OrderByDescending(rig => rig.Frames)
                .ThenBy(rig => rig.Label, StringComparer.OrdinalIgnoreCase),
        ];
    }

    private static void Add(
        Dictionary<(string? Filter, WbppMetric Metric), Bucket> buckets,
        LightRow row,
        WbppMetric metric,
        double? value)
    {
        if (value is not { } number || !double.IsFinite(number))
        {
            return;
        }

        var key = (row.Filter, metric);
        if (!buckets.TryGetValue(key, out var bucket))
        {
            buckets[key] = bucket = new Bucket();
        }

        bucket.Values.Add(number);
        if (row.Night is { } night)
        {
            bucket.Nights.Add(night);
        }
    }

    // ponytail: one pass over every LIGHT frame of the library, like RigBaselinesCache.Load, per
    // call. Called once per export page open and per Settings rig change, so no cache here.
    private static List<LightRow> ReadLightRows(AliasMap map, SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            SELECT i.telescope, i.camera, i.filter_used, i.session_date, i.median_hfr, i.fwhm,
                   i.eccentricity, i.eccentricity_source, i.guiding_rms_arcsec
            FROM images i
            WHERE i.{SqlFragments.LightFrameOnly};
            """;

        var rows = new List<LightRow>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new LightRow(
                map.CanonicalTelescope(SqlReaders.ReadText(reader, 0)),
                map.CanonicalCamera(SqlReaders.ReadText(reader, 1)),
                map.CanonicalFilter(SqlReaders.ReadText(reader, 2)),
                SqlReaders.ReadDate(reader, 3),
                SqlReaders.ReadNullableDouble(reader, 4),
                SqlReaders.ReadNullableDouble(reader, 5),
                SqlReaders.ReadNullableDouble(reader, 6),
                SqlReaders.ReadText(reader, 7),
                SqlReaders.ReadNullableDouble(reader, 8)));
        }

        return rows;
    }

    private List<LightRow> ReadLightRows(AliasMap map)
    {
        using var context = new GalactiLogContext(GalactiLogContextOptions.Create(connectionString.Value));
        context.Database.OpenConnection();
        return ReadLightRows(map, (SqliteConnection)context.Database.GetDbConnection());
    }

    private sealed record LightRow(
        string? Telescope,
        string? Camera,
        string? Filter,
        DateOnly? Night,
        double? Hfr,
        double? Fwhm,
        double? Eccentricity,
        string? EccentricitySource,
        double? Rms);

    private sealed class Bucket
    {
        public List<double> Values { get; } = [];

        public HashSet<DateOnly> Nights { get; } = [];
    }

    private sealed class NullableIgnoreCase : IEqualityComparer<string?>
    {
        public static readonly NullableIgnoreCase Instance = new();

        public bool Equals(string? x, string? y) => StringComparer.OrdinalIgnoreCase.Equals(x, y);

        public int GetHashCode(string? value)
            => value is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(value);
    }

    private sealed class BucketComparer : IEqualityComparer<(string? Filter, WbppMetric Metric)>
    {
        public static readonly BucketComparer Instance = new();

        public bool Equals((string? Filter, WbppMetric Metric) x, (string? Filter, WbppMetric Metric) y)
            => x.Metric == y.Metric && NullableIgnoreCase.Instance.Equals(x.Filter, y.Filter);

        public int GetHashCode((string? Filter, WbppMetric Metric) key)
            => HashCode.Combine(NullableIgnoreCase.Instance.GetHashCode(key.Filter), key.Metric);
    }

    private sealed class RigComparer : IEqualityComparer<(string? Telescope, string? Camera)>
    {
        public static readonly RigComparer Instance = new();

        public bool Equals((string? Telescope, string? Camera) x, (string? Telescope, string? Camera) y)
            => NullableIgnoreCase.Instance.Equals(x.Telescope, y.Telescope)
                && NullableIgnoreCase.Instance.Equals(x.Camera, y.Camera);

        public int GetHashCode((string? Telescope, string? Camera) key)
            => HashCode.Combine(
                NullableIgnoreCase.Instance.GetHashCode(key.Telescope),
                NullableIgnoreCase.Instance.GetHashCode(key.Camera));
    }
}
