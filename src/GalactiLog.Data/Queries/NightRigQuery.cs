using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GalactiLog.Data.Queries;

/// <summary>
/// What each rig captured on chosen nights: the LIGHT frames of each night split by canonical
/// telescope and camera, and within each rig by target. The local API's <c>list_nights</c> tool
/// reads it for the nights on the page it returns.
/// </summary>
/// <remarks>
/// <para>
/// The frames are exactly the ones <see cref="StatsQuery.CalendarSql"/> counts for a night (LIGHT,
/// on that <c>session_date</c>, whatever their target), so a night's rigs sum to its integration
/// and frame count. A frame whose <c>OBJECT</c> resolved to no target is kept, under its
/// <see cref="SqlFragments.GroupKeyExpression"/> group, so nothing the night's total counts goes
/// missing from the split. A frame of a merged-away target does not exist: a merge points the
/// loser's frames at the winner.
/// </para>
/// <para>
/// Telescope and camera names are folded through the alias map after the read, as every other
/// equipment figure is, and each night is bound as its invariant <c>yyyy-MM-dd</c> text.
/// </para>
/// </remarks>
public sealed class NightRigQuery(DatabaseConnectionString connectionString, AliasMapCache aliases)
{
    /// <summary>One entry per night and rig that has LIGHT frames, in date order, then the most
    /// integration first, ties by telescope and camera with the unnamed last. A rig's targets are
    /// the most integration first, ties by name. A night with no frame has no entry.</summary>
    public IReadOnlyList<NightRig> Read(IReadOnlyCollection<DateOnly> nights)
    {
        if (nights.Count == 0)
        {
            return [];
        }

        var map = aliases.Current;

        using var context = new GalactiLogContext(GalactiLogContextOptions.Create(connectionString.Value));
        context.Database.OpenConnection();
        var connection = (SqliteConnection)context.Database.GetDbConnection();

        var parameters = new SqlParameters();
        var dates = string.Join(
            ", ",
            nights.Distinct().Select(night => parameters.Add(night.ToString(SqlReaders.DateFormat, CultureInfo.InvariantCulture))));

        using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            SELECT i.session_date, i.telescope, i.camera, {SqlFragments.GroupKeyExpression}, t.primary_name,
                   sum(coalesce(i.exposure_time, 0)), count(i.id)
            FROM images i
            LEFT JOIN targets t ON t.id = i.resolved_target_id
            WHERE i.{SqlFragments.LightFrameOnly}
              AND i.session_date IN ({dates})
            GROUP BY i.session_date, i.telescope, i.camera, {SqlFragments.GroupKeyExpression};
            """;
        parameters.ApplyTo(command);

        var rigs = new Dictionary<(DateOnly, string?, string?), Dictionary<string, Share>>(RigKeyComparer.Instance);
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                if (SqlReaders.ReadDate(reader, 0) is not { } night)
                {
                    continue;
                }

                var key = (night, map.CanonicalTelescope(SqlReaders.ReadText(reader, 1)), map.CanonicalCamera(SqlReaders.ReadText(reader, 2)));
                if (!rigs.TryGetValue(key, out var targets))
                {
                    rigs[key] = targets = new Dictionary<string, Share>(StringComparer.OrdinalIgnoreCase);
                }

                // Two stored spellings of one rig land in one bucket, so one target can arrive
                // twice; its shares add up.
                var group = SqlReaders.ReadText(reader, 3) ?? "";
                var seconds = SqlReaders.ReadDouble(reader, 5);
                var frames = SqlReaders.ReadInt(reader, 6);
                if (targets.TryGetValue(group, out var share))
                {
                    targets[group] = share with { Seconds = share.Seconds + seconds, Frames = share.Frames + frames };
                }
                else
                {
                    var id = Guid.TryParse(group, out var parsed) ? parsed : (Guid?)null;
                    var name = id is null ? SqlFragments.DisplayNameOf(group) : SqlReaders.ReadText(reader, 4) ?? group;
                    targets[group] = new Share(id, name, seconds, frames);
                }
            }
        }

        return
        [
            .. rigs
                .Select(rig => new NightRig(
                    rig.Key.Item1,
                    rig.Key.Item2,
                    rig.Key.Item3,
                    rig.Value.Values.Sum(share => share.Seconds),
                    rig.Value.Values.Sum(share => share.Frames),
                    [
                        .. rig.Value.Values
                            .OrderByDescending(share => share.Seconds)
                            .ThenBy(share => share.Name, StringComparer.OrdinalIgnoreCase)
                            .Select(share => new NightRigTarget(share.Id, share.Name, share.Seconds, share.Frames)),
                    ]))
                .OrderBy(rig => rig.Night)
                .ThenByDescending(rig => rig.IntegrationSeconds)
                .ThenBy(rig => rig.Telescope is null)
                .ThenBy(rig => rig.Telescope, StringComparer.OrdinalIgnoreCase)
                .ThenBy(rig => rig.Camera is null)
                .ThenBy(rig => rig.Camera, StringComparer.OrdinalIgnoreCase),
        ];
    }

    private sealed record Share(Guid? Id, string Name, double Seconds, int Frames);

    // Canonical names compare without regard to case, as the alias map compares them.
    private sealed class RigKeyComparer : IEqualityComparer<(DateOnly, string?, string?)>
    {
        public static readonly RigKeyComparer Instance = new();

        public bool Equals((DateOnly, string?, string?) x, (DateOnly, string?, string?) y)
            => x.Item1 == y.Item1
                && StringComparer.OrdinalIgnoreCase.Equals(x.Item2, y.Item2)
                && StringComparer.OrdinalIgnoreCase.Equals(x.Item3, y.Item3);

        public int GetHashCode((DateOnly, string?, string?) key)
            => HashCode.Combine(
                key.Item1,
                key.Item2 is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(key.Item2),
                key.Item3 is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(key.Item3));
    }
}
