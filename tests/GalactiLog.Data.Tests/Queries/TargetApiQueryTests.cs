using GalactiLog.Core.Settings;
using GalactiLog.Data.Entities;
using GalactiLog.Data.Queries;
using GalactiLog.Data.Repositories;
using Xunit;

namespace GalactiLog.Data.Tests.Queries;

// The reads behind the local API's targets area. The API's own tests assert the JSON these
// become; the cases here are the ones that are about the query itself: which rows a statement
// reads, the order it puts them in, and every ordinal of the frame read.
public class TargetApiQueryTests
{
    private sealed class Fixture : IDisposable
    {
        private readonly TestDatabaseHandle _db;
        private readonly AliasMapCache _aliases;

        public Fixture(bool seed = false)
        {
            _db = TestDatabaseFactory.CreateMigratedDatabase();
            if (seed)
            {
                LibrarySeeder.Seed(_db.ConnectionString);
            }

            Settings = new SettingsStore(new SettingsRepository(_db.ConnectionString));
            _aliases = new AliasMapCache(Settings);
            Query = new TargetApiQuery(new DatabaseConnectionString(_db.ConnectionString), _aliases);
        }

        public string ConnectionString => _db.ConnectionString;

        public SettingsStore Settings { get; }

        public TargetApiQuery Query { get; }

        public Target Target(string name, Action<Target>? configure = null)
            => LibrarySeeder.AddTarget(ConnectionString, name, configure);

        public Image Frame(Target? target, DateOnly night, Action<Image>? configure = null)
            => LibrarySeeder.AddFrame(ConnectionString, target?.Id, night, configure);

        public void Dispose()
        {
            _aliases.Dispose();
            _db.Dispose();
        }
    }

    private static readonly DateOnly Night = new(2026, 3, 1);

    // ---- Find ----------------------------------------------------------------------------

    [Fact]
    public void Find_ReadsTheRowMergedOrNot_AndNullForAnUnknownId()
    {
        using var fixture = new Fixture();
        var winner = fixture.Target("M 31", target =>
        {
            target.CatalogId = "M 31";
            target.CommonName = "Andromeda Galaxy";
            target.Aliases = """["NGC 224"]""";
            target.Ra = 10.68;
            target.Dec = 41.27;
            target.ObjectType = "G";
            target.ReferenceThumbnailPath = "reference/m31.jpg";
        });
        var loser = fixture.Target("Andromeda", target => target.MergedIntoId = winner.Id);

        var found = fixture.Query.Find(winner.Id);

        Assert.NotNull(found);
        Assert.Equal(winner.Id, found.Id);
        Assert.Equal("M 31", found.PrimaryName);
        Assert.Equal("M 31", found.CatalogId);
        Assert.Equal("Andromeda Galaxy", found.CommonName);
        Assert.Equal(new[] { "NGC 224" }, found.Aliases);
        Assert.Equal(10.68, found.Ra);
        Assert.Equal(41.27, found.Dec);
        Assert.Equal("G", found.ObjectType);
        Assert.False(found.IsMerged);
        Assert.Equal("reference/m31.jpg", found.ReferenceThumbnailPath);
        Assert.True(fixture.Query.Find(loser.Id)!.IsMerged);
        Assert.Null(fixture.Query.Find(Guid.NewGuid()));
    }

    // ---- List ----------------------------------------------------------------------------

    [Fact]
    public void List_OverTheSeededLibrary_CountsEveryTargetAndEveryFrame()
    {
        using var fixture = new Fixture(seed: true);

        var page = fixture.Query.List(TargetApiSort.Name, descending: false, page: 1, pageSize: 50);

        Assert.Equal(LibrarySeeder.TargetCount, page.Total);
        Assert.Equal(
            LibrarySeeder.Targets.Select(target => target.PrimaryName).Order(StringComparer.OrdinalIgnoreCase),
            page.Rows.Select(row => row.Target.PrimaryName));
        Assert.Equal(LibrarySeeder.FrameCount, page.Rows.Sum(row => row.FrameCount));
        Assert.Equal(LibrarySeeder.TotalIntegrationSeconds, page.Rows.Sum(row => row.IntegrationSeconds));

        foreach (var row in page.Rows)
        {
            var seeded = LibrarySeeder.Targets.Single(target => target.Id == row.Target.Id);
            Assert.Equal(seeded.FrameCount, row.FrameCount);
            Assert.Equal(seeded.IntegrationSeconds, row.IntegrationSeconds);
            Assert.Equal(seeded.FirstSession, row.FirstSession);
            Assert.Equal(seeded.LastSession, row.LastSession);
            Assert.Equal(seeded.CatalogId, row.Target.CatalogId);
            Assert.Equal(seeded.Aliases, row.Target.Aliases);

            // Every seeded session holds all five filters, and the buckets sum to the total.
            Assert.Equal(LibrarySeeder.Filters.Order(), row.FilterTotals.Keys.Order());
            Assert.Equal(row.IntegrationSeconds, row.FilterTotals.Values.Sum());
        }

        // Target 0 alternates rigs between its sessions; every other target keeps one.
        var twoRigs = page.Rows.Single(row => row.Target.Id == LibrarySeeder.Targets[0].Id);
        Assert.Equal(new[] { "ASI2600MM", "ASI294MC", "FRA600", "RC8" }, twoRigs.Equipment);
        Assert.All(page.Rows.Where(row => row != twoRigs), row => Assert.Equal(2, row.Equipment.Count));
    }

    [Fact]
    public void List_LeavesOutUnresolvedGroupsMergedTargetsCalibrationFramesAndFramelessTargets()
    {
        using var fixture = new Fixture();
        var kept = fixture.Target("Kept");
        fixture.Frame(kept, Night);
        fixture.Frame(kept, Night, frame => frame.ImageType = "DARK");
        fixture.Frame(fixture.Target("Merged", target => target.MergedIntoId = kept.Id), Night);
        fixture.Frame(fixture.Target("Only darks"), Night, frame => frame.ImageType = "DARK");
        fixture.Target("No frames");
        fixture.Frame(null, Night, frame => frame.RawHeaders = LibrarySeeder.RawHeadersWithObject("Unresolved"));
        fixture.Frame(null, Night);

        var page = fixture.Query.List(TargetApiSort.Integration, descending: true, page: 1, pageSize: 50);

        var row = Assert.Single(page.Rows);
        Assert.Equal(1, page.Total);
        Assert.Equal(kept.Id, row.Target.Id);
        Assert.Equal(1, row.FrameCount);
        Assert.Equal(LibrarySeeder.ExposureSeconds, row.IntegrationSeconds);
    }

    [Fact]
    public void List_ATargetWithNoLastSessionOrNoEquipment_SortsLowest_AndTiesFallToTheName()
    {
        using var fixture = new Fixture();
        var dated = fixture.Target("Dated");
        var undated = fixture.Target("Undated");
        var alsoDated = fixture.Target("also dated");
        fixture.Frame(dated, Night, frame => frame.Camera = "B camera");
        fixture.Frame(alsoDated, Night, frame => frame.Telescope = "A scope");
        fixture.Frame(undated, Night, frame => frame.SessionDate = null);

        string[] Names(TargetApiSort sort, bool descending)
            => [.. fixture.Query.List(sort, descending, 1, 50).Rows.Select(row => row.Target.PrimaryName)];

        // Equal dates and equal integration fall to the name, ascending in both directions.
        Assert.Equal(new[] { "Undated", "also dated", "Dated" }, Names(TargetApiSort.LastSession, descending: false));
        Assert.Equal(new[] { "also dated", "Dated", "Undated" }, Names(TargetApiSort.LastSession, descending: true));
        Assert.Equal(new[] { "also dated", "Dated", "Undated" }, Names(TargetApiSort.Integration, descending: true));
        Assert.Equal(new[] { "Undated", "also dated", "Dated" }, Names(TargetApiSort.Equipment, descending: false));
        Assert.Equal(new[] { "Dated", "also dated", "Undated" }, Names(TargetApiSort.Equipment, descending: true));
        Assert.Equal(new[] { "Undated", "Dated", "also dated" }, Names(TargetApiSort.Name, descending: true));

        var row = fixture.Query.List(TargetApiSort.Name, false, 1, 50).Rows.Single(row => row.Target.Id == undated.Id);
        Assert.Null(row.FirstSession);
        Assert.Null(row.LastSession);
    }

    [Fact]
    public void List_FoldsFilterAndEquipmentSpellingsThroughTheAliasMap()
    {
        using var fixture = new Fixture();
        fixture.Settings.SaveFilters(new Dictionary<string, FilterSetting> { ["Ha"] = new() { Aliases = ["H-alpha"] } });
        fixture.Settings.SaveEquipment(new EquipmentSettings
        {
            Cameras = new() { ["ASI2600MM"] = new() { Aliases = ["ZWO ASI2600MM Pro"] } },
        });
        var target = fixture.Target("M 31");
        fixture.Frame(target, Night, frame => (frame.FilterUsed, frame.Camera, frame.ExposureTime) = ("Ha", "ASI2600MM", 100));
        fixture.Frame(target, Night, frame => (frame.FilterUsed, frame.Camera, frame.ExposureTime) = ("H-alpha", "ZWO ASI2600MM Pro", 50));
        fixture.Frame(target, Night, frame => (frame.FilterUsed, frame.ExposureTime) = (null, 25));

        var row = Assert.Single(fixture.Query.List(TargetApiSort.Equipment, false, 1, 50).Rows);

        Assert.Equal(175, row.IntegrationSeconds);
        Assert.Equal(150, Assert.Single(row.FilterTotals).Value);
        Assert.Equal("Ha", row.FilterTotals.Keys.Single());
        Assert.Equal(new[] { "ASI2600MM" }, row.Equipment);
    }

    [Fact]
    public void List_Pages_AndClampsANonsensePageAndSize()
    {
        using var fixture = new Fixture(seed: true);
        var all = fixture.Query.List(TargetApiSort.Integration, true, 1, 50).Rows;

        var second = fixture.Query.List(TargetApiSort.Integration, true, 2, 4);
        var beyond = fixture.Query.List(TargetApiSort.Integration, true, int.MaxValue, int.MaxValue);
        var clamped = fixture.Query.List(TargetApiSort.Integration, true, 0, 0);

        Assert.Equal(all.Skip(4).Select(row => row.Target.Id), second.Rows.Select(row => row.Target.Id));
        Assert.Equal(LibrarySeeder.TargetCount, second.Total);
        Assert.Empty(beyond.Rows);
        Assert.Equal(LibrarySeeder.TargetCount, beyond.Total);
        Assert.Equal(all[0].Target.Id, Assert.Single(clamped.Rows).Target.Id);
    }

    // ---- frames --------------------------------------------------------------------------

    [Fact]
    public void Frames_CarryEveryColumn()
    {
        using var fixture = new Fixture();
        var target = fixture.Target("M 31");
        var capture = new DateTime(2026, 3, 2, 1, 2, 3, 400);
        var stored = fixture.Frame(target, Night, frame =>
        {
            frame.CaptureDate = capture;
            frame.FilterUsed = "Ha";
            frame.ExposureTime = 1;
            frame.Telescope = "RC8";
            frame.Camera = "ASI2600MM";
            frame.MedianHfr = 2;
            frame.HfrStdev = 3;
            frame.Fwhm = 4;
            frame.MedianFwhm = 99;
            frame.Eccentricity = 5;
            frame.EccentricitySource = "header";
            frame.DetectedStars = 6;
            frame.GuidingRmsArcsec = 7;
            frame.GuidingRmsRaArcsec = 8;
            frame.GuidingRmsDecArcsec = 9;
            frame.GuidingRmsSource = "phd2";
            frame.AduMean = 10;
            frame.AduMedian = 11;
            frame.AduStdev = 12;
            frame.SkyQuality = 13;
            frame.CameraGain = 14;
            frame.SensorTemp = 15;
            frame.FocuserPosition = 16;
            frame.FocuserTemp = 17;
            frame.AltitudeDeg = 18;
            frame.Airmass = 19;
            frame.AmbientTemp = 20;
            frame.Humidity = 21;
            frame.CloudCover = 22;
            frame.ArcsecPerPixel = 23;
            frame.RaDeg = 24;
            frame.DecDeg = 25;
            frame.RotatorPosition = 26;
            frame.PierSide = "East";
        });

        var page = fixture.Query.Frames(target.Id, 1, 10);

        Assert.Equal(1, page.Total);
        Assert.Equal(
            new TargetApiFrame(
                stored.Id, capture, Night, "Ha", 1, "RC8", "ASI2600MM", 2, 3, 4, 5, "header", 6, 7, 8, 9, "phd2",
                10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, "East"),
            Assert.Single(page.Frames));
        Assert.Equal(page.Frames, fixture.Query.AllFrames(target.Id));
        Assert.Equal(page.Frames, fixture.Query.Session(target.Id, Night).Frames);
    }

    [Fact]
    public void Frames_AreLightFramesInCaptureOrder_UndatedLast_TiesById_AndPageWithoutGapOrRepeat()
    {
        using var fixture = new Fixture();
        var target = fixture.Target("M 31");
        var other = fixture.Target("M 42");
        var tied = Night.ToDateTime(new TimeOnly(22, 0));
        var frames = new List<Image>
        {
            fixture.Frame(target, Night, frame => frame.CaptureDate = null),
            fixture.Frame(target, Night, frame => frame.CaptureDate = tied),
            fixture.Frame(target, Night, frame => frame.CaptureDate = tied),
            fixture.Frame(target, Night.AddDays(1), frame => frame.CaptureDate = null),
            fixture.Frame(target, Night.AddDays(-1), frame => frame.CaptureDate = tied.AddDays(-1)),
        };
        fixture.Frame(target, Night, frame => frame.ImageType = "FLAT");
        fixture.Frame(other, Night);
        fixture.Frame(null, Night);

        // The storage form of an id is the provider's business, so the expected tiebreak is read
        // back from the database rather than assumed from Guid's own ordering.
        var expected = fixture.Query.AllFrames(target.Id).Select(frame => frame.Id).ToList();
        var paged = Enumerable.Range(1, 3).SelectMany(page => fixture.Query.Frames(target.Id, page, 2).Frames).ToList();

        Assert.Equal(5, fixture.Query.Frames(target.Id, 1, 2).Total);
        Assert.Equal(expected, paged.Select(frame => frame.Id));
        Assert.Equal(frames.Select(frame => frame.Id).Order(), expected.Order());
        Assert.Equal(frames[4].Id, expected[0]);
        Assert.Equal(new[] { frames[1].Id, frames[2].Id }.Order(), expected.Skip(1).Take(2).Order());
        Assert.All(paged.Take(3), frame => Assert.NotNull(frame.CaptureDate));
        Assert.All(paged.Skip(3), frame => Assert.Null(frame.CaptureDate));
        Assert.Empty(fixture.Query.Frames(target.Id, 4, 2).Frames);
        Assert.Empty(fixture.Query.Frames(Guid.NewGuid(), 1, 10).Frames);
    }

    // ---- one night -----------------------------------------------------------------------

    [Theory]
    [InlineData("""{"OFFSET":30}""", 30)]
    [InlineData("""{"OFFSET":30.0}""", 30)]
    [InlineData("""{"OFFSET":"25"}""", 25)]
    [InlineData("""{"OFFSET":"high"}""", null)]
    [InlineData("""{"OBJECT":"M 31"}""", null)]
    [InlineData(null, null)]
    public void Session_ReadsTheOffsetCard_OrNull(string? headers, int? expected)
    {
        using var fixture = new Fixture();
        var target = fixture.Target("M 31");
        fixture.Frame(target, Night, frame => frame.RawHeaders = headers);

        Assert.Equal(expected, fixture.Query.Session(target.Id, Night).Offset);
    }

    [Fact]
    public void Session_IsOneNightOfOneTarget_WithItsNoteAndItsFirstOffset()
    {
        using var fixture = new Fixture();
        var target = fixture.Target("M 31");
        var other = fixture.Target("M 42");
        var first = fixture.Frame(target, Night, frame => frame.CaptureDate = Night.ToDateTime(new TimeOnly(20, 0)));
        var second = fixture.Frame(target, Night, frame =>
        {
            frame.CaptureDate = Night.ToDateTime(new TimeOnly(21, 0));
            frame.RawHeaders = """{"OFFSET":50}""";
        });
        fixture.Frame(target, Night, frame =>
        {
            frame.CaptureDate = Night.ToDateTime(new TimeOnly(22, 0));
            frame.RawHeaders = """{"OFFSET":70}""";
        });
        fixture.Frame(target, Night.AddDays(1), frame => frame.RawHeaders = """{"OFFSET":10}""");
        fixture.Frame(other, Night, frame => frame.RawHeaders = """{"OFFSET":20}""");
        fixture.Frame(target, Night, frame => frame.ImageType = "DARK");
        LibrarySeeder.AddSessionNote(fixture.ConnectionString, target.Id, Night, "Clear.");
        LibrarySeeder.AddSessionNote(fixture.ConnectionString, other.Id, Night, "Not this one.");

        var session = fixture.Query.Session(target.Id, Night);
        var empty = fixture.Query.Session(target.Id, Night.AddDays(5));

        Assert.Equal(3, session.Frames.Count);
        Assert.Equal(new[] { first.Id, second.Id }, session.Frames.Take(2).Select(frame => frame.Id));
        Assert.Equal("Clear.", session.Notes);
        Assert.Equal(50, session.Offset);
        Assert.Empty(empty.Frames);
        Assert.Null(empty.Notes);
        Assert.Null(empty.Offset);
    }

    // ---- the thumbnail, the rotation and the calibration counts ---------------------------

    [Fact]
    public void LatestThumbnailPath_IsTheNewestDatedLightFramesWithOne()
    {
        using var fixture = new Fixture();
        var target = fixture.Target("M 31");
        var bare = fixture.Target("M 42");
        fixture.Frame(target, Night, frame => frame.ThumbnailPath = "old.jpg");
        fixture.Frame(target, Night.AddDays(2), frame => frame.ThumbnailPath = "new.jpg");
        fixture.Frame(target, Night.AddDays(3));
        fixture.Frame(target, Night.AddDays(4), frame => (frame.CaptureDate, frame.ThumbnailPath) = (null, "undated.jpg"));
        fixture.Frame(target, Night.AddDays(5), frame => (frame.ImageType, frame.ThumbnailPath) = ("FLAT", "flat.jpg"));
        fixture.Frame(bare, Night);

        Assert.Equal("new.jpg", fixture.Query.LatestThumbnailPath(target.Id));
        Assert.Null(fixture.Query.LatestThumbnailPath(bare.Id));
        Assert.Null(fixture.Query.LatestThumbnailPath(Guid.NewGuid()));
    }

    [Fact]
    public void LatestFrameRotation_PrefersTheColumn_ThenANumericCard()
    {
        using var fixture = new Fixture();
        var column = fixture.Target("Column");
        var card = fixture.Target("Card");
        var neither = fixture.Target("Neither");
        fixture.Frame(column, Night, frame => frame.RotatorPosition = 10);
        fixture.Frame(column, Night.AddDays(1), frame => (frame.RotatorPosition, frame.RawHeaders) = (20, """{"OBJCTROT":99}"""));
        fixture.Frame(column, Night.AddDays(2));
        fixture.Frame(card, Night, frame => frame.RawHeaders = """{"OBJCTROT":33.5}""");
        fixture.Frame(neither, Night, frame => frame.RawHeaders = """{"OBJCTROT":"north"}""");

        Assert.Equal(20, fixture.Query.LatestFrameRotation(column.Id));
        Assert.Equal(33.5, fixture.Query.LatestFrameRotation(card.Id));
        Assert.Null(fixture.Query.LatestFrameRotation(neither.Id));
    }

    [Fact]
    public void CalibrationCounts_AreByExactTypeAndCamera_AndEveryCamerasWhenNoneIsNamed()
    {
        using var fixture = new Fixture();
        void Add(string type, string? camera) => fixture.Frame(null, Night, frame => (frame.ImageType, frame.Camera) = (type, camera));
        Add("DARK", "A");
        Add("DARK", "A");
        Add("DARK", "B");
        Add("FLAT", "A");
        Add("BIAS", "B");
        Add("BIAS", null);
        Add("DARKFLAT", "A");
        Add("LIGHT", "A");

        Assert.Equal(new TargetApiCalibrationCounts(3, 1, 2), fixture.Query.CalibrationCounts([]));
        Assert.Equal(new TargetApiCalibrationCounts(2, 1, 0), fixture.Query.CalibrationCounts(["A"]));
        Assert.Equal(new TargetApiCalibrationCounts(3, 1, 1), fixture.Query.CalibrationCounts(["A", "B"]));
        Assert.Equal(new TargetApiCalibrationCounts(0, 0, 0), fixture.Query.CalibrationCounts(["C"]));
    }

    // ---- search --------------------------------------------------------------------------

    [Theory]
    [InlineData("sh2-129", "Sh 2-129", 1.0)]
    [InlineData("SH_2 129", "Sh 2-129", 1.0)]
    [InlineData("sh2", "Sh 2-129", 0.9)]
    [InlineData("129", "Sh 2-129", 0.8)]
    [InlineData("flying bat", "Flying Bat Nebula", 0.9)]
    [InlineData("ou4", "Ou 4", 1.0)]
    public void Search_ScoresTheCompactedNames_AndReportsTheOneThatMatched(string term, string matchedOn, double score)
    {
        using var fixture = new Fixture();
        var target = fixture.Target("Sh 2-129", row =>
        {
            row.CommonName = "Flying Bat Nebula";
            row.Aliases = """["Ou 4"]""";
        });
        fixture.Target("M 31");

        var hit = Assert.Single(fixture.Query.Search(term, 10));

        Assert.Equal(target.Id, hit.Id);
        Assert.Equal("Sh 2-129", hit.PrimaryName);
        Assert.Equal(new[] { "Ou 4" }, hit.Aliases);
        Assert.Equal(matchedOn, hit.MatchedOn);
        Assert.Equal(score, hit.Score);
    }

    [Fact]
    public void Search_RanksByScoreThenName_AndTheFuzzyTierRunsOnlyWhenNothingMatched()
    {
        using var fixture = new Fixture();
        fixture.Target("NGC 7000");
        fixture.Target("NGC 70");
        fixture.Target("Anything", row => row.Aliases = """["PGC 70"]""");
        fixture.Target("abc");

        var ranked = fixture.Query.Search("ngc 70", 10);

        // "abcd" is a substring of no name; against "abc" it shares 3 of 6 trigrams.
        var fuzzy = fixture.Query.Search("abcd", 10);
        var exactOnly = fixture.Query.Search("abc", 10);

        Assert.Equal(new[] { "NGC 70", "NGC 7000" }, ranked.Select(hit => hit.PrimaryName));
        Assert.Equal(new[] { 1.0, 0.9 }, ranked.Select(hit => hit.Score));
        Assert.Equal("NGC 70", Assert.Single(fixture.Query.Search("ngc 70", 1)).PrimaryName);
        Assert.Empty(fixture.Query.Search("zzzz", 10));
        Assert.Empty(fixture.Query.Search("   ", 10));
        Assert.Empty(fixture.Query.Search("ngc", 0));
        Assert.Equal("abc", Assert.Single(exactOnly).PrimaryName);
        Assert.Equal(0.5, Assert.Single(fuzzy).Score);
        Assert.Equal("abc", fuzzy[0].MatchedOn);
    }

    [Fact]
    public void Search_OffersNoUnresolvedNameAndNoMergedTarget()
    {
        using var fixture = new Fixture();
        var winner = fixture.Target("M 31");
        fixture.Target("Andromeda", row => row.MergedIntoId = winner.Id);
        fixture.Frame(null, Night, frame => frame.RawHeaders = LibrarySeeder.RawHeadersWithObject("Andromeda Mosaic"));

        Assert.Empty(fixture.Query.Search("andromeda", 10));
        Assert.Equal(winner.Id, Assert.Single(fixture.Query.Search("m31", 10)).Id);
    }
}
