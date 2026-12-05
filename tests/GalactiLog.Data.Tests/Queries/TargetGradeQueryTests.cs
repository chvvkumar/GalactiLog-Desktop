using GalactiLog.Core.Metrics;
using GalactiLog.Core.Settings;
using GalactiLog.Data.Entities;
using GalactiLog.Data.Queries;
using GalactiLog.Data.Repositories;
using Xunit;

namespace GalactiLog.Data.Tests.Queries;

/// <summary>
/// <see cref="TargetGradeQuery"/> must give every frame the verdict the frame table gives it, so
/// each case compares it with <see cref="SessionDetailQuery"/>'s own grading of the same night
/// rather than with numbers worked out here.
/// </summary>
public sealed class TargetGradeQueryTests : IDisposable
{
    private static readonly DateOnly First = new(2025, 3, 1);
    private static readonly DateOnly Second = new(2025, 3, 2);
    private static readonly DateOnly History = new(2024, 11, 4);

    private readonly TestDatabaseHandle _db;
    private readonly AliasMapCache _aliases;
    private readonly SessionDetailQuery _sessions;
    private readonly TargetGradeQuery _grades;

    public TargetGradeQueryTests()
    {
        _db = TestDatabaseFactory.CreateMigratedDatabase();
        var connection = new DatabaseConnectionString(_db.ConnectionString);
        _aliases = new AliasMapCache(new SettingsStore(new SettingsRepository(_db.ConnectionString)));
        var rig = new RigBaselinesCache(connection, _aliases);
        _sessions = new SessionDetailQuery(connection, _aliases, rig);
        _grades = new TargetGradeQuery(connection, _aliases, rig);
    }

    public void Dispose()
    {
        _aliases.Dispose();
        _db.Dispose();
    }

    // Ten frames a night with a spread on every axis and one bad frame, plus library history on
    // the same rig under another target so the rig baseline differs from the night's.
    private Guid Seed()
    {
        var target = LibrarySeeder.AddTarget(_db.ConnectionString, "Graded").Id;
        foreach (var (night, shift) in new[] { (First, 0.0), (Second, 0.4) })
        {
            for (var index = 0; index < 10; index++)
            {
                var bad = index == 9;
                var i = index;
                LibrarySeeder.AddFrame(_db.ConnectionString, target, night, image =>
                {
                    Rig(image);
                    image.CaptureDate = night.ToDateTime(new TimeOnly(21, i));
                    image.MedianHfr = bad ? 6.0 : 2.0 + shift + (0.1 * i);
                    image.Eccentricity = bad ? 0.8 : 0.3 + (0.01 * i);
                    image.EccentricitySource = "header";
                    image.DetectedStars = bad ? 100 : 900 + (10 * i);
                });
            }
        }

        var history = LibrarySeeder.AddTarget(_db.ConnectionString, "History").Id;
        for (var index = 0; index < 12; index++)
        {
            var i = index;
            LibrarySeeder.AddFrame(_db.ConnectionString, history, History, image =>
            {
                Rig(image);
                image.MedianHfr = 3.0 + (0.2 * i);
                image.Eccentricity = 0.4 + (0.02 * i);
                image.EccentricitySource = "header";
                image.DetectedStars = 500 + (20 * i);
            });
        }

        return target;
    }

    private static void Rig(Image image)
    {
        image.Telescope = "Tel";
        image.Camera = "Cam";
        image.FilterUsed = "L";
    }

    // The frame table's own verdicts for one night, by image id.
    private Dictionary<Guid, double?> TableScores(Guid target, DateOnly night, GradingBaseline baseline, GradeAxes axes)
    {
        var detail = _sessions.Get(target.ToString(), night);
        Assert.NotNull(detail);
        return detail.Frames.ToDictionary(frame => frame.ImageId, frame => frame.Grading?.RowScore(baseline, axes));
    }

    public static TheoryData<GradingBaseline, GradeAxes> Settings => new()
    {
        { GradingBaseline.Session, GradeAxes.All },
        { GradingBaseline.Rig, GradeAxes.All },
        { GradingBaseline.Session, GradeAxes.Hfr },
        { GradingBaseline.Rig, GradeAxes.Stars | GradeAxes.Eccentricity },
    };

    [Theory]
    [MemberData(nameof(Settings))]
    public void Grade_GivesEveryFrameTheFrameTablesScoreAndBand(GradingBaseline baseline, GradeAxes axes)
    {
        var target = Seed();

        var verdicts = _grades.Grade(target, baseline, axes);

        Assert.Equal(20, verdicts.Count);
        var expected = TableScores(target, First, baseline, axes)
            .Concat(TableScores(target, Second, baseline, axes))
            .ToDictionary();
        foreach (var verdict in verdicts)
        {
            Assert.Equal(expected[verdict.ImageId], verdict.RowScore);
            Assert.Equal(FrameQuality.BandForScore(expected[verdict.ImageId]), verdict.Band);
        }

        // The fixture is only worth something if it grades and rejects.
        Assert.All(verdicts, verdict => Assert.NotNull(verdict.Band));
        Assert.Contains(verdicts, verdict => verdict.Band == QualityBand.Reject);
        Assert.Contains(verdicts, verdict => verdict.Band != QualityBand.Reject);
    }

    [Fact]
    public void Grade_ANightsStoredAxes_OverrideTheDefault()
    {
        var target = Seed();
        new TargetWriteRepository(new DatabaseConnectionString(_db.ConnectionString))
            .SaveSessionGradeAxes(target, First, GradeAxesText.ToStored(GradeAxes.Hfr));

        var verdicts = _grades.Grade(target, GradingBaseline.Session, GradeAxes.All);

        var first = TableScores(target, First, GradingBaseline.Session, GradeAxes.Hfr);
        var second = TableScores(target, Second, GradingBaseline.Session, GradeAxes.All);
        Assert.All(verdicts, verdict => Assert.Equal(
            verdict.SessionDate == First ? first[verdict.ImageId] : second[verdict.ImageId],
            verdict.RowScore));
    }

    [Fact]
    public void Grade_OverSomeNights_GradesEachOverAllItsFrames()
    {
        var target = Seed();

        var verdicts = _grades.Grade(target, GradingBaseline.Session, GradeAxes.All, [Second]);

        var expected = TableScores(target, Second, GradingBaseline.Session, GradeAxes.All);
        Assert.Equal(10, verdicts.Count);
        Assert.All(verdicts, verdict => Assert.Equal(expected[verdict.ImageId], verdict.RowScore));
        Assert.Empty(_grades.Grade(target, GradingBaseline.Session, GradeAxes.All, []));
    }

    [Fact]
    public void Grade_AFrameInNoNight_IsUngraded_AndASparseNightToo()
    {
        var target = LibrarySeeder.AddTarget(_db.ConnectionString, "Sparse").Id;
        LibrarySeeder.AddFrame(_db.ConnectionString, target, First, image =>
        {
            Rig(image);
            image.SessionDate = null;
            image.MedianHfr = 2.0;
            image.ExposureTime = 120;
        });
        for (var index = 0; index < 3; index++)
        {
            LibrarySeeder.AddFrame(_db.ConnectionString, target, Second, image =>
            {
                Rig(image);
                image.MedianHfr = 2.0 + index;
            });
        }

        var verdicts = _grades.Grade(target, GradingBaseline.Session, GradeAxes.All);

        Assert.Equal(4, verdicts.Count);
        Assert.All(verdicts, verdict =>
        {
            Assert.Null(verdict.RowScore);
            Assert.Null(verdict.Band);
        });
        Assert.Equal(120, verdicts.Single(verdict => verdict.SessionDate is null).ExposureSeconds);
    }
}
