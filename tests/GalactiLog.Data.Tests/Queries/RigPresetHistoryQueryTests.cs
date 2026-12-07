using GalactiLog.Core.Settings;
using GalactiLog.Core.Wbpp;
using GalactiLog.Data.Entities;
using GalactiLog.Data.Queries;
using GalactiLog.Data.Repositories;
using Xunit;

namespace GalactiLog.Data.Tests.Queries;

/// <summary>
/// <see cref="RigPresetHistoryQuery"/>: the whole-library per rig, per filter history behind the
/// quality chips' presets, and the rig list for the Settings picker. Every case builds its own small
/// library rather than using <c>LibrarySeeder.Seed</c>, because the cases are about which frames a
/// rig, a filter and a night admit, and a seeded library hides that.
/// </summary>
public class RigPresetHistoryQueryTests
{
    private static readonly DateOnly Night1 = new(2025, 3, 1);

    private sealed class Library : IDisposable
    {
        private readonly TestDatabaseHandle _db = TestDatabaseFactory.CreateMigratedDatabase();
        private readonly AliasMapCache _aliases;

        public Library()
        {
            Settings = new SettingsStore(new SettingsRepository(_db.ConnectionString));
            _aliases = new AliasMapCache(Settings);
            Query = new RigPresetHistoryQuery(new DatabaseConnectionString(_db.ConnectionString), _aliases);
        }

        public SettingsStore Settings { get; }

        public RigPresetHistoryQuery Query { get; }

        public void Frame(DateOnly night, Action<Image> configure)
            => LibrarySeeder.AddFrame(_db.ConnectionString, null, night, configure);

        public void Dispose()
        {
            _aliases.Dispose();
            _db.Dispose();
        }
    }

    private static Action<Image> Light(
        string telescope = "Scope",
        string camera = "Cam",
        string? filter = "L",
        double? hfr = null,
        double? fwhm = null,
        double? ecc = null,
        string? eccSource = "header",
        double? rms = null,
        string type = "LIGHT")
        => image =>
        {
            image.Telescope = telescope;
            image.Camera = camera;
            image.FilterUsed = filter;
            image.MedianHfr = hfr;
            image.Fwhm = fwhm;
            image.Eccentricity = ecc;
            image.EccentricitySource = eccSource;
            image.GuidingRmsArcsec = rms;
            image.ImageType = type;
        };

    private static void Fill(Library library, int nights, int perNight, Func<int, Action<Image>> frame)
    {
        var n = 0;
        for (var night = 0; night < nights; night++)
        {
            for (var i = 0; i < perNight; i++)
            {
                library.Frame(Night1.AddDays(night), frame(n++));
            }
        }
    }

    [Fact]
    public void Read_ComputesMedianMadCountAndNights_ForTheRigAndFilterOnly()
    {
        using var library = new Library();
        // 20 frames over 4 nights, hfr 1.0 .. 1.19 for the asked rig and filter.
        Fill(library, 4, 5, n => Light(hfr: 1.0 + (n * 0.01)));
        // Noise that must not leak in: another filter, another telescope, another camera, a flat.
        library.Frame(Night1, Light(filter: "R", hfr: 9));
        library.Frame(Night1, Light(telescope: "Other", hfr: 9));
        library.Frame(Night1, Light(camera: "OtherCam", hfr: 9));
        library.Frame(Night1, Light(hfr: 9, type: "FLAT"));

        var rows = library.Query.Read("Scope", "Cam", ["L"]);

        var hfr = Assert.Single(rows, row => row.Metric == WbppMetric.Hfr);
        Assert.Equal("L", hfr.Filter);
        Assert.Equal(20, hfr.N);
        Assert.Equal(4, hfr.Nights);
        Assert.Equal(1.095, hfr.Median, 6);
        Assert.Equal(0.05, hfr.Mad, 6);
        Assert.DoesNotContain(rows, row => row.Metric != WbppMetric.Hfr);
    }

    [Fact]
    public void ReadAllFilters_CoversEveryFilterOfTheRigIncludingNone_AndNoOtherRig()
    {
        using var library = new Library();
        library.Frame(Night1, Light(filter: "L", hfr: 2.0));
        library.Frame(Night1, Light(filter: "R", hfr: 3.0));
        library.Frame(Night1, Light(filter: null, hfr: 4.0));
        library.Frame(Night1, Light(telescope: "Other", filter: "L", hfr: 9));

        var all = library.Query.ReadAllFilters("Scope", "Cam");

        Assert.Equal(3, all.Count);
        Assert.Equal(
            new HashSet<string?> { "L", "R", null },
            all.Select(row => row.Filter).ToHashSet());
        Assert.DoesNotContain(all, row => row.Median > 4.5);
        Assert.Equal(
            library.Query.Read("Scope", "Cam", ["L", "R", null]),
            all);
        Assert.Empty(library.Query.ReadAllFilters("Nowhere", "Cam"));
    }

    [Fact]
    public void Read_IgnoresNonPositiveHfr_AndCountsNightsOnlyOverContributingFrames()
    {
        using var library = new Library();
        library.Frame(Night1, Light(hfr: 0));
        library.Frame(Night1.AddDays(1), Light(hfr: 0));
        library.Frame(Night1.AddDays(2), Light(hfr: 2.0));
        library.Frame(Night1.AddDays(2), Light(hfr: 3.0));

        var rows = library.Query.Read("Scope", "Cam", ["L"]);

        var hfr = Assert.Single(rows);
        Assert.Equal(2, hfr.N);
        Assert.Equal(1, hfr.Nights);
        Assert.Equal(2.5, hfr.Median, 6);
    }

    [Fact]
    public void Read_EccentricityPoolsOnlyTheLibrarysModalSource()
    {
        using var library = new Library();
        Fill(library, 3, 4, n => Light(ecc: 0.5, eccSource: "header"));
        // A minority source, on the asked rig and on another rig: neither pools.
        library.Frame(Night1, Light(ecc: 0.9, eccSource: "ellipticity"));
        library.Frame(Night1, Light(telescope: "Other", ecc: 0.9, eccSource: "ellipticity"));

        var ecc = Assert.Single(library.Query.Read("Scope", "Cam", ["L"]), row => row.Metric == WbppMetric.Ecc);

        Assert.Equal(12, ecc.N);
        Assert.Equal(0.5, ecc.Median, 6);
        Assert.Equal(0.0, ecc.Mad, 6);
    }

    [Fact]
    public void Read_ReturnsAllFourLowerIsBetterMetrics_NeverStars()
    {
        using var library = new Library();
        Fill(library, 3, 2, n => Light(hfr: 1.5, fwhm: 2.5, ecc: 0.5, rms: 0.8));

        var rows = library.Query.Read("Scope", "Cam", ["L"]);

        Assert.Equal(
            [WbppMetric.Hfr, WbppMetric.Ecc, WbppMetric.Fwhm, WbppMetric.Rms],
            rows.Select(row => row.Metric));
    }

    [Fact]
    public void Read_FoldsFilterAliases_AndMatchesNamesWithoutRegardToCase()
    {
        using var library = new Library();
        library.Settings.SaveFilters(new Dictionary<string, FilterSetting>
        {
            ["OIII"] = new FilterSetting { Aliases = ["O3"] },
        });
        library.Frame(Night1, Light(filter: "O3", hfr: 2));
        library.Frame(Night1.AddDays(1), Light(filter: "OIII", hfr: 4));
        library.Frame(Night1, Light(telescope: "scope", camera: "CAM", filter: "oiii", hfr: 6));

        var rows = library.Query.Read("Scope", "Cam", ["OIII"]);

        var hfr = Assert.Single(rows);
        Assert.Equal("OIII", hfr.Filter, ignoreCase: true);
        Assert.Equal(3, hfr.N);
        Assert.Equal(2, hfr.Nights);
    }

    [Fact]
    public void Read_SeveralFilters_ComesBackOrderedByFilter_AndNullFilterIsSelectable()
    {
        using var library = new Library();
        library.Frame(Night1, Light(filter: "R", hfr: 1));
        library.Frame(Night1, Light(filter: "G", hfr: 1));
        library.Frame(Night1, Light(filter: null, hfr: 1));
        library.Frame(Night1, Light(filter: "B", hfr: 1));

        var rows = library.Query.Read("Scope", "Cam", ["R", "G", null]);

        Assert.Equal([null, "G", "R"], rows.Select(row => row.Filter));
    }

    [Fact]
    public void Read_NoFiltersOrUnknownRig_IsEmpty()
    {
        using var library = new Library();
        library.Frame(Night1, Light(hfr: 1));

        Assert.Empty(library.Query.Read("Scope", "Cam", []));
        Assert.Empty(library.Query.Read("Nope", "Cam", ["L"]));
    }

    [Fact]
    public void Read_FeedsTheResolver_WhichAppliesTheFiftyFrameThreeNightGate()
    {
        using var library = new Library();
        // 50 frames over 3 nights qualifies; 50 frames in 2 nights does not (filter G).
        Fill(library, 3, 17, n => Light(filter: "L", hfr: 1.0 + ((n % 10) * 0.1)));
        Fill(library, 2, 25, n => Light(filter: "G", hfr: 5.0 + ((n % 10) * 0.1)));

        var rows = library.Query.Read("Scope", "Cam", ["L", "G"]);
        var hfr = QualityPresets.HistoryLadder(WbppMetric.Hfr, rows);

        Assert.NotNull(hfr);
        var l = Assert.Single(rows, row => row.Filter == "L" && row.Metric == WbppMetric.Hfr);
        Assert.Equal(51, l.N);
        Assert.Equal(QualityPresets.HistoryValue(l, PresetStep.Strict), hfr.Strict);
        var g = Assert.Single(rows, row => row.Filter == "G" && row.Metric == WbppMetric.Hfr);
        Assert.Equal(2, g.Nights);
        Assert.False(QualityPresets.Qualifies(g));
    }

    [Fact]
    public void ListRigs_MergesAliasSpellings_AndOrdersByFrameCount()
    {
        using var library = new Library();
        library.Frame(Night1, Light(telescope: "Alpha", camera: "C1"));
        library.Frame(Night1, Light(telescope: "alpha", camera: "c1"));
        library.Frame(Night1, Light(telescope: "Beta", camera: "C2"));
        library.Frame(Night1, Light(telescope: "Beta", camera: "C2"));
        library.Frame(Night1, Light(telescope: "Beta", camera: "C2"));
        library.Frame(Night1, Light(telescope: "Gamma", camera: "C3", type: "DARK"));

        var rigs = library.Query.ListRigs();

        Assert.Equal(2, rigs.Count);
        Assert.Equal("Beta / C2", rigs[0].Label);
        Assert.Equal(3, rigs[0].Frames);
        Assert.Equal("Beta", rigs[0].Telescope);
        Assert.Equal("C2", rigs[0].Camera);
        Assert.Equal(2, rigs[1].Frames);
        Assert.Equal("Alpha / C1", rigs[1].Label, ignoreCase: true);
    }

    [Fact]
    public void ListRigs_SpellsAMissingHalfAsUnknown_LikeTheFrameRowLabel()
    {
        using var library = new Library();
        library.Frame(Night1, image =>
        {
            image.Telescope = null;
            image.Camera = "Cam";
        });

        var rig = Assert.Single(library.Query.ListRigs());

        Assert.Equal("Unknown / Cam", rig.Label);
        Assert.Null(rig.Telescope);
    }
}
