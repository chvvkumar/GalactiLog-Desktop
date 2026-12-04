using GalactiLog.Data.Entities;
using GalactiLog.Data.Repositories;
using Xunit;

namespace GalactiLog.Data.Tests.Repositories;

// A target merge and the per-night grade axes: the loser's selections follow its frames to the
// winner wherever the winner holds none for that night, and the winner's own selection stands
// where it does. The move is not in the manifest, so an unmerge leaves it where it is.
public class SessionGradeAxesMergeTests : IDisposable
{
    private readonly TestDatabaseHandle _db;
    private readonly MergeRepository _merge;

    public SessionGradeAxesMergeTests()
    {
        _db = TestDatabaseFactory.CreateMigratedDatabase();
        _merge = new MergeRepository(new DatabaseConnectionString(_db.ConnectionString));
    }

    public void Dispose() => _db.Dispose();

    private static DateOnly Date(int day) => new(2025, 1, day);

    private Guid NewTarget(string primaryName) => LibrarySeeder.AddTarget(_db.ConnectionString, primaryName).Id;

    private SessionGradeAxes Axes(Guid targetId, int day, string axes)
        => LibrarySeeder.AddSessionGradeAxes(_db.ConnectionString, targetId, Date(day), axes);

    private List<SessionGradeAxes> RowsOf(Guid targetId)
    {
        using var context = new GalactiLogContext(GalactiLogContextOptions.Create(_db.ConnectionString));
        return [.. context.SessionGradeAxes.Where(row => row.TargetId == targetId).OrderBy(row => row.SessionDate)];
    }

    // Red against a merge that moves nothing: every surface reads a night's selection by the
    // winner's id afterwards, so the loser's narrowed night would silently grade by the default.
    [Fact]
    public void Merge_MovesTheLosersSelectionsToTheWinner_WhereTheWinnerHasNone()
    {
        var winner = NewTarget("NGC 7000");
        var loser = NewTarget("Sh2-117");
        LibrarySeeder.AddFrame(_db.ConnectionString, loser, Date(4));
        var moved = Axes(loser, 4, "hfr,eccentricity");
        var own = Axes(winner, 9, "stars");

        var result = _merge.Merge(winner, loser);

        Assert.Equal(MergeStatus.Merged, result.Status);
        var rows = RowsOf(winner);
        Assert.Equal([moved.Id, own.Id], rows.Select(row => row.Id));
        Assert.Equal(["hfr,eccentricity", "stars"], rows.Select(row => row.Axes));
        Assert.Equal([Date(4), Date(9)], rows.Select(row => row.SessionDate));
        Assert.Empty(RowsOf(loser));
    }

    // Red against a re-key that overwrites or collides: the winner's own selection for a night is
    // what the user set on the target that survives, and the unique index refuses a second row.
    [Fact]
    public void Merge_WhereTheWinnerAlreadyHasTheNight_TheWinnersSelectionStands()
    {
        var winner = NewTarget("NGC 7000");
        var loser = NewTarget("Sh2-117");
        var winners = Axes(winner, 4, "stars");
        var losers = Axes(loser, 4, "hfr");
        var free = Axes(loser, 5, "eccentricity");

        var result = _merge.Merge(winner, loser);

        Assert.Equal(MergeStatus.Merged, result.Status);
        var rows = RowsOf(winner);
        Assert.Equal([winners.Id, free.Id], rows.Select(row => row.Id));
        Assert.Equal(["stars", "eccentricity"], rows.Select(row => row.Axes));

        // The colliding row stays keyed to the loser, untouched.
        var left = Assert.Single(RowsOf(loser));
        Assert.Equal(losers.Id, left.Id);
        Assert.Equal("hfr", left.Axes);
    }

    [Fact]
    public void Unmerge_LeavesAMovedSelectionOnTheWinner()
    {
        // The move is not recorded in the manifest, the rule the mosaic nights follow.
        var winner = NewTarget("NGC 7000");
        var loser = NewTarget("Sh2-117");
        var moved = Axes(loser, 4, "hfr");
        Assert.Equal(MergeStatus.Merged, _merge.Merge(winner, loser).Status);

        Assert.Equal(UnmergeStatus.Unmerged, _merge.Unmerge(loser).Status);

        Assert.Equal(moved.Id, Assert.Single(RowsOf(winner)).Id);
        Assert.Empty(RowsOf(loser));
    }
}
