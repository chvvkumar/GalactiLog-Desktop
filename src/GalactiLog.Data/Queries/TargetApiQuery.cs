using System.Globalization;
using GalactiLog.Core.Aliases;
using GalactiLog.Core.Targets;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GalactiLog.Data.Queries;

/// <summary>
/// The reads behind the local API's targets area that no dashboard query already makes: the
/// target list restricted to resolved targets, a target's frames across every night, one night's
/// frames, the newest thumbnail, the calibration counts and the name search. Each is the web
/// application's <c>/api/v1</c> rule (<c>backend/app/api/v1/routes.py</c>) over this schema.
/// </summary>
/// <remarks>
/// <para>
/// A target here is always a <c>targets</c> row. An unresolved <c>obj:</c> group has no id any
/// API route accepts, so every statement joins or filters on <c>resolved_target_id</c> and none
/// uses <see cref="SqlFragments.GroupKeyExpression"/>.
/// </para>
/// <para>
/// No statement selects <c>file_path</c>, <c>file_name</c> or the whole of <c>raw_headers</c>, so
/// a caller cannot hand out what this never read. The two paths that are read
/// (<c>thumbnail_path</c> and <c>reference_thumbnail_path</c>) exist to be passed to the
/// thumbnail cache. Every caller-supplied value is a bound parameter.
/// </para>
/// <para>
/// Like the other queries in this namespace each call opens a short-lived
/// <see cref="GalactiLogContext"/>, so <see cref="PragmaConnectionInterceptor"/> stays in the
/// path, and the type is safe to call from several request threads at once.
/// </para>
/// </remarks>
public sealed class TargetApiQuery(DatabaseConnectionString connectionString, AliasMapCache aliases)
{
    /// <summary>Spec 9.7's similarity threshold, which the fuzzy tier of <see cref="Search"/>
    /// shares with the dashboard's search.</summary>
    public const double FuzzyThreshold = TargetSearchQuery.Threshold;

    private const string IdentityColumns =
        "t.id, t.primary_name, t.catalog_id, t.common_name, t.aliases, t.ra, t.dec, t.object_type,"
        + " t.merged_into_id, t.reference_thumbnail_path";

    private const int IdentityColumnCount = 10;

    // 35 columns, read by ReadFrame in this order.
    private const string FrameColumns =
        """
        i.id, i.capture_date, i.session_date, i.filter_used, i.exposure_time, i.telescope, i.camera,
        i.median_hfr, i.hfr_stdev, i.fwhm, i.eccentricity, i.eccentricity_source, i.detected_stars,
        i.guiding_rms_arcsec, i.guiding_rms_ra_arcsec, i.guiding_rms_dec_arcsec, i.guiding_rms_source,
        i.adu_mean, i.adu_median, i.adu_stdev, i.sky_quality, i.camera_gain, i.sensor_temp,
        i.focuser_position, i.focuser_temp, i.altitude_deg, i.airmass, i.ambient_temp, i.humidity,
        i.cloud_cover, i.arcsec_per_pixel,
        i.ra_deg, i.dec_deg, i.rotator_position, i.pier_side
        """;

    // Capture time ascending with the frames that have none last, then id, so a page boundary
    // never repeats or skips a frame. SQLite sorts NULL first on its own, hence the leading term.
    private const string CaptureOrder = "i.capture_date IS NULL, i.capture_date, i.id";

    private const string OffsetCard = "json_extract(i.raw_headers, '$.OFFSET')";

    private const string RotationCard = "json_extract(i.raw_headers, '$.OBJCTROT')";

    /// <summary>The row for <paramref name="targetId"/>, merged away or not, or null when there is
    /// none.</summary>
    public TargetApiIdentity? Find(Guid targetId)
    {
        using var context = Open(out var connection);
        var parameters = new SqlParameters();

        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {IdentityColumns} FROM targets t WHERE t.id = {parameters.Add(targetId)};";
        parameters.ApplyTo(command);

        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadIdentity(reader) : null;
    }

    /// <summary>One page of the resolved, unmerged targets that have at least one LIGHT frame.</summary>
    /// <remarks>
    /// The order is decided in memory over one aggregate row per target. Nothing is lost by that:
    /// the grouping has to read every LIGHT frame whichever way the page is cut, and the equipment
    /// order compares canonical names, which only the alias map can produce. A target with no last
    /// session or no equipment sorts as the lowest value, which is the web's <c>NULLS FIRST</c>
    /// ascending and <c>NULLS LAST</c> descending. Ties fall to the name and then the id, both
    /// ascending whatever the direction, so two requests for the same page agree.
    /// </remarks>
    /// <param name="page">1-based; clamped to at least 1.</param>
    /// <param name="pageSize">Clamped to at least 1.</param>
    /// <param name="fromNight">The first night counted, inclusive, or null for no lower bound.</param>
    /// <param name="toNight">The last night counted, inclusive, or null for no upper bound. With
    /// either bound every total (integration, frames, filter totals, equipment, first and last
    /// night) covers only the frames whose <c>session_date</c> is in the window, and a target with
    /// no frame in it is not listed.</param>
    public TargetApiPage List(
        TargetApiSort sort, bool descending, int page, int pageSize, DateOnly? fromNight = null, DateOnly? toNight = null)
    {
        var map = aliases.Current;
        page = Math.Max(1, page);
        pageSize = Math.Max(1, pageSize);
        var window = new NightWindow(fromNight, toNight);

        using var context = Open(out var connection);

        var groups = ReadGroups(connection, window);
        var equipment = sort == TargetApiSort.Equipment ? ReadEquipment(connection, map, null, window) : null;
        groups.Sort(Order(sort, descending, equipment));

        var offset = (long)(page - 1) * pageSize;
        if (offset >= groups.Count)
        {
            return new TargetApiPage([], groups.Count);
        }

        var slice = groups.GetRange((int)offset, (int)Math.Min(pageSize, groups.Count - offset));
        var ids = slice.ConvertAll(group => group.Target.Id);
        equipment ??= ReadEquipment(connection, map, ids, window);
        var filterTotals = ReadFilterTotals(connection, map, ids, window);

        var rows = slice.ConvertAll(group => new TargetApiRow(
            group.Target,
            group.IntegrationSeconds,
            group.FrameCount,
            group.FirstSession,
            group.LastSession,
            filterTotals.TryGetValue(group.Target.Id, out var totals)
                ? totals
                : new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase),
            equipment.TryGetValue(group.Target.Id, out var names) ? [.. names] : []));

        return new TargetApiPage(rows, groups.Count);
    }

    /// <summary>One page of a target's LIGHT frames in capture order, optionally kept to one telescope,
    /// one camera and a window of nights. <see cref="TargetApiFramePage.Total"/> counts the frames
    /// that match.</summary>
    /// <remarks>
    /// A rig name matches a frame when the two fold to the same canonical name through the alias map,
    /// compared without regard to case, so either the canonical name or any of its aliases selects
    /// every frame stored under any of its spellings. The fold happens here, over the target's
    /// distinct stored spellings, and the statement is then restricted to the spellings that
    /// matched, so paging stays in SQL. A frame with no telescope (or camera) recorded never
    /// matches a telescope (or camera) restriction.
    /// </remarks>
    /// <param name="page">1-based; clamped to at least 1.</param>
    /// <param name="pageSize">Clamped to at least 1.</param>
    /// <param name="telescope">The telescope to keep, or null or blank for every one.</param>
    /// <param name="camera">The camera to keep, or null or blank for every one.</param>
    /// <param name="fromNight">The first night returned, inclusive, or null for no lower bound.</param>
    /// <param name="toNight">The last night returned, inclusive, or null for no upper bound.</param>
    public TargetApiFramePage Frames(
        Guid targetId, int page, int pageSize, string? telescope = null, string? camera = null,
        DateOnly? fromNight = null, DateOnly? toNight = null)
    {
        page = Math.Max(1, page);
        pageSize = Math.Max(1, pageSize);

        using var context = Open(out var connection);
        var parameters = new SqlParameters();
        var scope = $"i.{SqlFragments.LightFrameOnly} AND i.resolved_target_id = {parameters.Add(targetId)}"
            + new NightWindow(fromNight, toNight).Clause(parameters);

        if (!string.IsNullOrWhiteSpace(telescope) || !string.IsNullOrWhiteSpace(camera))
        {
            var rig = RigClause(connection, targetId, telescope, camera, parameters);
            if (rig is null)
            {
                return new TargetApiFramePage([], 0);
            }

            scope += rig;
        }

        using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            SELECT count(*) FROM images i WHERE {scope};

            SELECT {FrameColumns}
            FROM images i
            WHERE {scope}
            ORDER BY {CaptureOrder}
            LIMIT {parameters.Add(pageSize)} OFFSET {parameters.Add((long)(page - 1) * pageSize)};
            """;
        parameters.ApplyTo(command);

        using var reader = command.ExecuteReader();
        var total = reader.Read() ? SqlReaders.ReadInt(reader, 0) : 0;

        reader.NextResult();
        return new TargetApiFramePage(ReadFrames(reader), total);
    }

    /// <summary>A target's LIGHT frames per canonical (telescope, camera, filter), the most
    /// integration first, ties by telescope, camera and filter with the unnamed last. The rows
    /// cover every frame the target's totals count, so their seconds and frames sum to those
    /// totals; a frame that records no telescope, camera or filter is in a row with that name
    /// null.</summary>
    public IReadOnlyList<TargetApiRigTotal> RigTotals(Guid targetId)
    {
        var map = aliases.Current;

        using var context = Open(out var connection);
        var parameters = new SqlParameters();

        using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            SELECT i.telescope, i.camera, i.filter_used, sum(coalesce(i.exposure_time, 0)), count(*)
            FROM images i
            WHERE i.{SqlFragments.LightFrameOnly} AND i.resolved_target_id = {parameters.Add(targetId)}
            GROUP BY i.telescope, i.camera, i.filter_used;
            """;
        parameters.ApplyTo(command);

        // Stored spellings that fold to one canonical name sum into one row.
        var rows = new Dictionary<(string?, string?, string?), (double Seconds, int Frames)>(RigKeyComparer.Instance);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var key = (
                map.CanonicalTelescope(SqlReaders.ReadText(reader, 0)),
                map.CanonicalCamera(SqlReaders.ReadText(reader, 1)),
                map.CanonicalFilter(SqlReaders.ReadText(reader, 2)));
            var (seconds, frames) = rows.GetValueOrDefault(key);
            rows[key] = (seconds + SqlReaders.ReadDouble(reader, 3), frames + SqlReaders.ReadInt(reader, 4));
        }

        return
        [
            .. rows
                .Select(row => new TargetApiRigTotal(row.Key.Item1, row.Key.Item2, row.Key.Item3, row.Value.Seconds, row.Value.Frames))
                .OrderByDescending(row => row.IntegrationSeconds)
                .ThenBy(row => row.Telescope is null)
                .ThenBy(row => row.Telescope, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.Camera is null)
                .ThenBy(row => row.Camera, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.Filter is null)
                .ThenBy(row => row.Filter, StringComparer.OrdinalIgnoreCase),
        ];
    }

    // The WHERE fragment that keeps a target's frames to the stored spellings of one canonical
    // telescope and camera, with each spelling a bound parameter; null when no frame of the
    // target matches, which the caller answers as an empty page without a second statement.
    private string? RigClause(
        SqliteConnection connection, Guid targetId, string? telescope, string? camera, SqlParameters parameters)
    {
        var map = aliases.Current;
        var wantTelescope = Fold(map.CanonicalTelescope, telescope);
        var wantCamera = Fold(map.CanonicalCamera, camera);

        var telescopes = new HashSet<string>(StringComparer.Ordinal);
        var cameras = new HashSet<string>(StringComparer.Ordinal);
        var lookup = new SqlParameters();
        using (var command = connection.CreateCommand())
        {
            command.CommandText =
                $"""
                SELECT DISTINCT i.telescope, i.camera
                FROM images i
                WHERE i.{SqlFragments.LightFrameOnly} AND i.resolved_target_id = {lookup.Add(targetId)};
                """;
            lookup.ApplyTo(command);

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (wantTelescope is not null && SqlReaders.ReadText(reader, 0) is { } rawTelescope
                    && string.Equals(map.CanonicalTelescope(rawTelescope), wantTelescope, StringComparison.OrdinalIgnoreCase))
                {
                    telescopes.Add(rawTelescope);
                }

                if (wantCamera is not null && SqlReaders.ReadText(reader, 1) is { } rawCamera
                    && string.Equals(map.CanonicalCamera(rawCamera), wantCamera, StringComparison.OrdinalIgnoreCase))
                {
                    cameras.Add(rawCamera);
                }
            }
        }

        if ((wantTelescope is not null && telescopes.Count == 0) || (wantCamera is not null && cameras.Count == 0))
        {
            return null;
        }

        var clause = "";
        if (wantTelescope is not null)
        {
            clause += $" AND i.telescope IN ({string.Join(", ", telescopes.Select(name => parameters.Add(name)))})";
        }

        if (wantCamera is not null)
        {
            clause += $" AND i.camera IN ({string.Join(", ", cameras.Select(name => parameters.Add(name)))})";
        }

        return clause;
    }

    // A caller's name folded to its canonical form, so an alias selects what its canonical name
    // does; null for a blank name, which restricts nothing.
    private static string? Fold(Func<string?, string?> canonical, string? name)
        => string.IsNullOrWhiteSpace(name) ? null : canonical(name.Trim()) ?? name.Trim();

    // Canonical names compare without regard to case, as the alias map compares them.
    private sealed class RigKeyComparer : IEqualityComparer<(string?, string?, string?)>
    {
        public static readonly RigKeyComparer Instance = new();

        public bool Equals((string?, string?, string?) x, (string?, string?, string?) y)
            => StringComparer.OrdinalIgnoreCase.Equals(x.Item1, y.Item1)
                && StringComparer.OrdinalIgnoreCase.Equals(x.Item2, y.Item2)
                && StringComparer.OrdinalIgnoreCase.Equals(x.Item3, y.Item3);

        public int GetHashCode((string?, string?, string?) key)
            => HashCode.Combine(
                key.Item1 is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(key.Item1),
                key.Item2 is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(key.Item2),
                key.Item3 is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(key.Item3));
    }

    /// <summary>Every LIGHT frame of a target in capture order, for the export, which groups all
    /// of them.</summary>
    //
    // ponytail: one small record per frame of one target is held in memory, exactly as
    // TargetDetailQuery holds them. Ceiling: a 20 000 frame target is a few megabytes. Upgrade
    // path if it ever matters: group by night, filter and exposure in SQL and keep only the
    // medians' inputs.
    public IReadOnlyList<TargetApiFrame> AllFrames(Guid targetId)
    {
        using var context = Open(out var connection);
        var parameters = new SqlParameters();

        using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            SELECT {FrameColumns}
            FROM images i
            WHERE i.{SqlFragments.LightFrameOnly} AND i.resolved_target_id = {parameters.Add(targetId)}
            ORDER BY {CaptureOrder};
            """;
        parameters.ApplyTo(command);

        using var reader = command.ExecuteReader();
        return ReadFrames(reader);
    }

    /// <summary>One night of a target. <see cref="TargetApiSession.Frames"/> is empty when the
    /// target has no LIGHT frame on that night, and the note is still read.</summary>
    public TargetApiSession Session(Guid targetId, DateOnly sessionDate)
    {
        using var context = Open(out var connection);
        var parameters = new SqlParameters();
        var idParam = parameters.Add(targetId);

        // Spec 5.1 stores session_date as an invariant yyyy-MM-dd string and every query binds it
        // that way; binding a DateOnly would let the provider choose a form.
        var dateParam = parameters.Add(sessionDate.ToString(SqlReaders.DateFormat, CultureInfo.InvariantCulture));
        var scope = $"i.{SqlFragments.LightFrameOnly} AND i.resolved_target_id = {idParam} AND i.session_date = {dateParam}";

        using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            SELECT {FrameColumns}
            FROM images i
            WHERE {scope}
            ORDER BY {CaptureOrder};

            SELECT notes FROM session_notes
            WHERE target_id = {idParam} AND session_date = {dateParam};

            SELECT {OffsetCard}
            FROM images i
            WHERE {scope} AND {OffsetCard} IS NOT NULL
            ORDER BY {CaptureOrder}
            LIMIT 1;
            """;
        parameters.ApplyTo(command);

        using var reader = command.ExecuteReader();
        var frames = ReadFrames(reader);

        reader.NextResult();
        var notes = reader.Read() ? SqlReaders.ReadText(reader, 0) : null;

        reader.NextResult();
        var offset = reader.Read() ? WholeNumber(reader.GetValue(0)) : null;

        return new TargetApiSession(frames, notes, offset);
    }

    /// <summary>The stored thumbnail path of the target's most recent LIGHT frame that has one,
    /// or null. For the thumbnail cache only.</summary>
    public string? LatestThumbnailPath(Guid targetId)
    {
        using var context = Open(out var connection);
        var parameters = new SqlParameters();

        using var command = connection.CreateCommand();

        // Descending puts SQLite's NULLs last by itself, which is the web's NULLS LAST.
        command.CommandText =
            $"""
            SELECT i.thumbnail_path
            FROM images i
            WHERE i.{SqlFragments.LightFrameOnly}
              AND i.resolved_target_id = {parameters.Add(targetId)}
              AND i.thumbnail_path IS NOT NULL
            ORDER BY i.capture_date DESC, i.id DESC
            LIMIT 1;
            """;
        parameters.ApplyTo(command);

        return command.ExecuteScalar() is string path ? path : null;
    }

    /// <summary>The rotation of the target's most recent LIGHT frame that records one: the
    /// <c>rotator_position</c> column, else a numeric <c>OBJCTROT</c> card. What the web reports
    /// as a target's position angle when the catalog has none.</summary>
    public double? LatestFrameRotation(Guid targetId)
    {
        const string rotation =
            $"coalesce(i.rotator_position, CASE WHEN typeof({RotationCard}) IN ('integer', 'real') THEN {RotationCard} END)";

        using var context = Open(out var connection);
        var parameters = new SqlParameters();

        using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            SELECT {rotation}
            FROM images i
            WHERE i.{SqlFragments.LightFrameOnly}
              AND i.resolved_target_id = {parameters.Add(targetId)}
              AND {rotation} IS NOT NULL
            ORDER BY i.capture_date DESC, i.id DESC
            LIMIT 1;
            """;
        parameters.ApplyTo(command);

        using var reader = command.ExecuteReader();
        return reader.Read() ? SqlReaders.ReadNullableDouble(reader, 0) : null;
    }

    /// <summary>The library's DARK, FLAT and BIAS frame counts, by exact <c>image_type</c>.</summary>
    /// <param name="cameras">Stored camera names to restrict the count to, compared exactly as
    /// the web compares them. Empty counts every camera's.</param>
    public TargetApiCalibrationCounts CalibrationCounts(IReadOnlyCollection<string> cameras)
    {
        using var context = Open(out var connection);
        var parameters = new SqlParameters();
        var cameraClause = cameras.Count == 0
            ? ""
            : $" AND i.camera IN ({string.Join(", ", cameras.Select(camera => parameters.Add(camera)))})";

        using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            SELECT i.image_type, count(*)
            FROM images i
            WHERE i.image_type IN ('DARK', 'FLAT', 'BIAS'){cameraClause}
            GROUP BY i.image_type;
            """;
        parameters.ApplyTo(command);

        var darks = 0;
        var flats = 0;
        var bias = 0;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var count = SqlReaders.ReadInt(reader, 1);
            switch (reader.GetString(0))
            {
                case "DARK":
                    darks = count;
                    break;
                case "FLAT":
                    flats = count;
                    break;
                default:
                    bias = count;
                    break;
            }
        }

        return new TargetApiCalibrationCounts(darks, flats, bias);
    }

    /// <summary>
    /// Resolved, unmerged targets matching a name, best first, ties broken by primary name.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The web's two tiers (<c>target_listing.search_targets</c>). First the query and each of the
    /// primary name, the catalog id, the common name and every alias are compared with case,
    /// spaces, hyphens and underscores dropped, so <c>m31</c> finds <c>M 31</c> and <c>sh2-129</c>
    /// finds <c>Sh 2-129</c>; each name is scored separately and the best one is reported. Only
    /// when that finds nothing does the fuzzy tier run, with
    /// <see cref="Trigram.Similarity"/> standing in for PostgreSQL's <c>word_similarity</c>, as
    /// it does for the dashboard's search.
    /// </para>
    /// <para>
    /// An unresolved <c>OBJECT</c> string is never a result: no other API route accepts its id.
    /// The web's common-name table lookup is not made here; a target's own
    /// <c>common_name</c> covers the names the resolver wrote from it.
    /// </para>
    /// </remarks>
    public IReadOnlyList<TargetApiSearchHit> Search(string term, int limit)
    {
        var trimmed = term?.Trim() ?? "";
        if (trimmed.Length == 0 || limit <= 0)
        {
            return [];
        }

        // ponytail: a full read of targets per search, as TargetSearchQuery makes. Ceiling: a
        // library with tens of thousands of targets.
        var targets = new List<TargetApiIdentity>();
        using (var context = Open(out var connection))
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT {IdentityColumns} FROM targets t WHERE t.merged_into_id IS NULL;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                targets.Add(ReadIdentity(reader));
            }
        }

        var compact = Compact(trimmed);
        var hits = compact.Length == 0 ? [] : Score(targets, name => CompactScore(compact, name));
        if (hits.Count == 0)
        {
            hits = Score(targets, name => Trigram.Similarity(trimmed, name) is var score && score >= FuzzyThreshold ? score : null);
        }

        return
        [
            .. hits
                .OrderByDescending(hit => hit.Score)
                .ThenBy(hit => hit.PrimaryName, StringComparer.Ordinal)
                .ThenBy(hit => hit.Id)
                .Take(limit),
        ];
    }

    // ---- the search's scoring ----------------------------------------------------------

    private static List<TargetApiSearchHit> Score(List<TargetApiIdentity> targets, Func<string, double?> score)
    {
        var hits = new List<TargetApiSearchHit>();
        foreach (var target in targets)
        {
            // The first name to reach the best score keeps it, which puts the primary name ahead
            // of an alias that scores the same.
            double? best = null;
            string? matchedOn = null;
            foreach (var name in (string?[])[target.PrimaryName, target.CatalogId, target.CommonName, .. target.Aliases])
            {
                if (!string.IsNullOrWhiteSpace(name) && score(name) is { } value && (best is null || value > best))
                {
                    best = value;
                    matchedOn = name;
                }
            }

            if (best is { } found)
            {
                hits.Add(new TargetApiSearchHit(target.Id, target.PrimaryName, target.Aliases, matchedOn, found));
            }
        }

        return hits;
    }

    /// <summary>Upper-cased with spaces, hyphens and underscores removed: <c>SH 2-129</c> becomes
    /// <c>SH2129</c>.</summary>
    internal static string Compact(string value)
        => value.ToUpperInvariant().Replace(" ", "", StringComparison.Ordinal)
            .Replace("-", "", StringComparison.Ordinal)
            .Replace("_", "", StringComparison.Ordinal);

    private static double? CompactScore(string compactQuery, string name)
    {
        var compactName = Compact(name);
        if (string.Equals(compactName, compactQuery, StringComparison.Ordinal))
        {
            return 1.0;
        }

        if (compactName.StartsWith(compactQuery, StringComparison.Ordinal))
        {
            return 0.9;
        }

        return compactName.Contains(compactQuery, StringComparison.Ordinal) ? 0.8 : null;
    }

    // ---- the list's three reads --------------------------------------------------------

    private static List<Group> ReadGroups(SqliteConnection connection, NightWindow window)
    {
        var parameters = new SqlParameters();
        using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            SELECT {IdentityColumns},
                   sum(coalesce(i.exposure_time, 0)), count(*), min(i.session_date), max(i.session_date)
            FROM images i
            JOIN targets t ON t.id = i.resolved_target_id
            WHERE i.{SqlFragments.LightFrameOnly} AND t.merged_into_id IS NULL{window.Clause(parameters)}
            GROUP BY t.id;
            """;
        parameters.ApplyTo(command);

        var groups = new List<Group>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            groups.Add(new Group(
                ReadIdentity(reader),
                SqlReaders.ReadDouble(reader, IdentityColumnCount),
                SqlReaders.ReadInt(reader, IdentityColumnCount + 1),
                SqlReaders.ReadDate(reader, IdentityColumnCount + 2),
                SqlReaders.ReadDate(reader, IdentityColumnCount + 3)));
        }

        return groups;
    }

    // Null ids reads every target's equipment, which only the equipment order needs.
    private static Dictionary<Guid, SortedSet<string>> ReadEquipment(
        SqliteConnection connection, AliasMap map, List<Guid>? ids, NightWindow window)
    {
        var parameters = new SqlParameters();
        using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            SELECT DISTINCT i.resolved_target_id, i.telescope, i.camera
            FROM images i
            JOIN targets t ON t.id = i.resolved_target_id
            WHERE i.{SqlFragments.LightFrameOnly} AND t.merged_into_id IS NULL{IdClause(ids, parameters)}{window.Clause(parameters)};
            """;
        parameters.ApplyTo(command);

        var equipment = new Dictionary<Guid, SortedSet<string>>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var id = reader.GetGuid(0);
            if (!equipment.TryGetValue(id, out var names))
            {
                equipment[id] = names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            if (map.CanonicalTelescope(SqlReaders.ReadText(reader, 1)) is { } telescope)
            {
                names.Add(telescope);
            }

            if (map.CanonicalCamera(SqlReaders.ReadText(reader, 2)) is { } camera)
            {
                names.Add(camera);
            }
        }

        return equipment;
    }

    private static Dictionary<Guid, Dictionary<string, double>> ReadFilterTotals(
        SqliteConnection connection, AliasMap map, List<Guid> ids, NightWindow window)
    {
        var parameters = new SqlParameters();
        using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            SELECT i.resolved_target_id, i.filter_used, sum(coalesce(i.exposure_time, 0))
            FROM images i
            WHERE i.{SqlFragments.LightFrameOnly}{IdClause(ids, parameters)}{window.Clause(parameters)}
            GROUP BY i.resolved_target_id, i.filter_used
            ORDER BY i.filter_used;
            """;
        parameters.ApplyTo(command);

        var totals = new Dictionary<Guid, Dictionary<string, double>>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            // Stored spellings that fold to one canonical name sum into one bucket, and a frame
            // with no filter is in none.
            if (map.CanonicalFilter(SqlReaders.ReadText(reader, 1)) is not { } filter)
            {
                continue;
            }

            var id = reader.GetGuid(0);
            if (!totals.TryGetValue(id, out var bucket))
            {
                totals[id] = bucket = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            }

            bucket[filter] = bucket.GetValueOrDefault(filter) + SqlReaders.ReadDouble(reader, 2);
        }

        return totals;
    }

    private static string IdClause(List<Guid>? ids, SqlParameters parameters)
        => ids is null
            ? ""
            : $" AND i.resolved_target_id IN ({string.Join(", ", ids.Select(id => parameters.Add(id)))})";

    private static Comparison<Group> Order(
        TargetApiSort sort, bool descending, Dictionary<Guid, SortedSet<string>>? equipment)
    {
        Comparison<Group> key = sort switch
        {
            TargetApiSort.Name => (_, _) => 0,
            TargetApiSort.LastSession => (a, b) => Nullable.Compare(a.LastSession, b.LastSession),
            TargetApiSort.Equipment => (a, b) => string.Compare(
                EquipmentKey(equipment, a), EquipmentKey(equipment, b), StringComparison.OrdinalIgnoreCase),
            _ => (a, b) => a.IntegrationSeconds.CompareTo(b.IntegrationSeconds),
        };

        // The name is the key itself for a name sort and the tiebreak for every other.
        var nameDirection = sort == TargetApiSort.Name && descending ? -1 : 1;
        return (a, b) =>
        {
            var compared = descending ? key(b, a) : key(a, b);
            if (compared != 0)
            {
                return compared;
            }

            compared = nameDirection * string.Compare(
                a.Target.PrimaryName, b.Target.PrimaryName, StringComparison.OrdinalIgnoreCase);
            return compared != 0 ? compared : a.Target.Id.CompareTo(b.Target.Id);
        };
    }

    // The web's equipment_sort_key: the target's canonical names in order, joined by a space.
    // Null, which string.Compare puts below every string, when the target records none.
    private static string? EquipmentKey(Dictionary<Guid, SortedSet<string>>? equipment, Group group)
        => equipment is not null && equipment.TryGetValue(group.Target.Id, out var names) && names.Count > 0
            ? string.Join(' ', names)
            : null;

    // ---- row reads ---------------------------------------------------------------------

    private GalactiLogContext Open(out SqliteConnection connection)
    {
        var context = new GalactiLogContext(GalactiLogContextOptions.Create(connectionString.Value));
        context.Database.OpenConnection();
        connection = (SqliteConnection)context.Database.GetDbConnection();
        return context;
    }

    private static TargetApiIdentity ReadIdentity(SqliteDataReader reader)
        => new(
            reader.GetGuid(0),
            reader.GetString(1),
            SqlReaders.ReadText(reader, 2),
            SqlReaders.ReadText(reader, 3),
            SqlReaders.ParseAliases(SqlReaders.ReadText(reader, 4)),
            SqlReaders.ReadNullableDouble(reader, 5),
            SqlReaders.ReadNullableDouble(reader, 6),
            SqlReaders.ReadText(reader, 7),
            !reader.IsDBNull(8),
            SqlReaders.ReadText(reader, 9));

    private static List<TargetApiFrame> ReadFrames(SqliteDataReader reader)
    {
        var frames = new List<TargetApiFrame>();
        while (reader.Read())
        {
            frames.Add(ReadFrame(reader));
        }

        return frames;
    }

    // Every ordinal is written out in FrameColumns' order, and
    // Frames_CarryEveryColumn asserts all of them against one fully populated frame.
    private static TargetApiFrame ReadFrame(SqliteDataReader reader)
        => new(
            reader.GetGuid(0),
            SqlReaders.ReadNullableDateTime(reader, 1),
            SqlReaders.ReadDate(reader, 2),
            SqlReaders.ReadText(reader, 3),
            SqlReaders.ReadNullableDouble(reader, 4),
            SqlReaders.ReadText(reader, 5),
            SqlReaders.ReadText(reader, 6),
            SqlReaders.ReadNullableDouble(reader, 7),
            SqlReaders.ReadNullableDouble(reader, 8),
            SqlReaders.ReadNullableDouble(reader, 9),
            SqlReaders.ReadNullableDouble(reader, 10),
            SqlReaders.ReadText(reader, 11),
            SqlReaders.ReadNullableInt(reader, 12),
            SqlReaders.ReadNullableDouble(reader, 13),
            SqlReaders.ReadNullableDouble(reader, 14),
            SqlReaders.ReadNullableDouble(reader, 15),
            SqlReaders.ReadText(reader, 16),
            SqlReaders.ReadNullableDouble(reader, 17),
            SqlReaders.ReadNullableDouble(reader, 18),
            SqlReaders.ReadNullableDouble(reader, 19),
            SqlReaders.ReadNullableDouble(reader, 20),
            SqlReaders.ReadNullableInt(reader, 21),
            SqlReaders.ReadNullableDouble(reader, 22),
            SqlReaders.ReadNullableInt(reader, 23),
            SqlReaders.ReadNullableDouble(reader, 24),
            SqlReaders.ReadNullableDouble(reader, 25),
            SqlReaders.ReadNullableDouble(reader, 26),
            SqlReaders.ReadNullableDouble(reader, 27),
            SqlReaders.ReadNullableDouble(reader, 28),
            SqlReaders.ReadNullableDouble(reader, 29),
            SqlReaders.ReadNullableDouble(reader, 30),
            SqlReaders.ReadNullableDouble(reader, 31),
            SqlReaders.ReadNullableDouble(reader, 32),
            SqlReaders.ReadNullableDouble(reader, 33),
            SqlReaders.ReadText(reader, 34));

    // An OFFSET card is a number in every header that carries one, and json_extract hands a
    // quoted one back as text. Anything that is not a whole number in int range answers null
    // rather than failing the night's read.
    private static int? WholeNumber(object value)
    {
        var number = value switch
        {
            long whole => whole,
            double real when double.IsFinite(real) => Math.Truncate(real),
            string text when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                && double.IsFinite(parsed) => Math.Truncate(parsed),
            _ => (double?)null,
        };

        return number is >= int.MinValue and <= int.MaxValue ? (int)number.Value : null;
    }

    // An inclusive range of imaging nights on images.session_date. Spec 5.1 stores a night as an
    // invariant yyyy-MM-dd string, so the bounds are bound in that form and compare as text, which
    // orders as the dates do. A frame with no session_date is outside any bounded window.
    private readonly record struct NightWindow(DateOnly? From, DateOnly? To)
    {
        public string Clause(SqlParameters parameters)
            => (From is { } from ? $" AND i.session_date >= {parameters.Add(Night(from))}" : "")
                + (To is { } to ? $" AND i.session_date <= {parameters.Add(Night(to))}" : "");

        private static string Night(DateOnly night) => night.ToString(SqlReaders.DateFormat, CultureInfo.InvariantCulture);
    }

    private sealed record Group(
        TargetApiIdentity Target,
        double IntegrationSeconds,
        int FrameCount,
        DateOnly? FirstSession,
        DateOnly? LastSession);
}
