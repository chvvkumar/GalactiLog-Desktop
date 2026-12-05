using GalactiLog.Data.Queries;
using GalactiLog.Data.Repositories;
using Xunit;

namespace GalactiLog.Data.Tests.Queries;

// MosaicPointingQuery: a panel is where the LIGHT frames it counts point, through the same
// membership join of spec 5.24 the mosaic figures use, and the catalogued position of every
// contributing target rides along as the caller's fallback.
public class MosaicPointingQueryTests : IDisposable
{
    private readonly TestDatabaseHandle _db = TestDatabaseFactory.CreateMigratedDatabase();
    private readonly MosaicRepository _repository;
    private readonly MosaicPointingQuery _query;

    public MosaicPointingQueryTests()
    {
        _repository = new MosaicRepository(new DatabaseConnectionString(_db.ConnectionString));
        _query = new MosaicPointingQuery(new DatabaseConnectionString(_db.ConnectionString));
    }

    public void Dispose() => _db.Dispose();

    private static DateOnly Night(int day) => new(2026, 3, day);

    private Guid NewTarget(string name, double? ra = null, double? dec = null)
        => LibrarySeeder.AddTarget(_db.ConnectionString, name, target => (target.Ra, target.Dec) = (ra, dec)).Id;

    private void Frame(Guid target, int day, string? label, double? ra, double? dec, string imageType = "LIGHT")
        => LibrarySeeder.AddFrame(_db.ConnectionString, target, Night(day), image =>
        {
            image.PanelLabel = label;
            image.RaDeg = ra;
            image.DecDeg = dec;
            image.ImageType = imageType;
        });

    [Fact]
    public void AMosaicThatDoesNotExist_OrHasNoRows_AnswersTwoEmptyMaps()
    {
        var bare = _repository.Create("Bare");
        _repository.AddPanel(bare, "Panel 1");

        foreach (var id in new[] { Guid.NewGuid(), bare })
        {
            var pointing = _query.Get(id);

            Assert.Empty(pointing.Panels);
            Assert.Empty(pointing.Targets);
        }
    }

    [Fact]
    public void APanel_IsTheUpperMedianOfItsCountedFrames_EachAxisOnItsOwn()
    {
        var target = NewTarget("NGC 7000", 314.7, 44.3);
        Frame(target, 1, "Panel 1", 314.6, 44.0);
        Frame(target, 1, "Panel 1", 314.0, 44.3);
        Frame(target, 1, "Panel 1", 314.4, 44.1);
        Frame(target, 2, "Panel 1", 314.2, 44.2);
        var mosaic = _repository.Create("North America");
        var panel = _repository.AddPanel(mosaic, "Panel 1");
        _repository.IncludeNight(panel, target, Night(1), "Panel 1");
        _repository.IncludeNight(panel, target, Night(2), "Panel 1");

        var pointing = _query.Get(mosaic);

        // Sorted, RA is 314.0 314.2 314.4 314.6 and Dec 44.0 44.1 44.2 44.3: element 4 / 2 of
        // each, a value some frame carried and never the mean of the middle two.
        Assert.Equal(new SkyPoint(314.4, 44.2), Assert.Single(pointing.Panels).Value);
        Assert.Equal(panel, pointing.Panels.Keys.Single());
        Assert.Equal(new SkyPoint(314.7, 44.3), pointing.Targets[target]);
    }

    [Fact]
    public void OnlyTheFramesAPanelCounts_Place_It()
    {
        var target = NewTarget("NGC 7000");
        Frame(target, 1, "Panel 1", 10, 20);
        Frame(target, 1, "Panel 2", 50, 60);
        Frame(target, 1, "Panel 1", 99, 99, imageType: "DARK");
        Frame(target, 1, "Panel 1", null, 45);
        Frame(target, 1, "Panel 1", 45, null);
        Frame(target, 2, "Panel 1", 70, 80);
        Frame(target, 3, null, 30, 40);
        var mosaic = _repository.Create("North America");
        var first = _repository.AddPanel(mosaic, "Panel 1");
        var second = _repository.AddPanel(mosaic, "Panel 2");
        var third = _repository.AddPanel(mosaic, "Panel 3");
        _repository.IncludeNight(first, target, Night(1), "panel 1");
        _repository.IncludeNight(second, target, Night(1), "Panel 2");
        _repository.IncludeNight(third, target, Night(3), null);

        var pointing = _query.Get(mosaic);

        // Night 2 is not included, the dark is not a LIGHT frame and a frame missing either
        // coordinate places nothing. The label matches case-insensitively and a null label
        // matches the frames that carry none.
        Assert.Equal(new SkyPoint(10, 20), pointing.Panels[first]);
        Assert.Equal(new SkyPoint(50, 60), pointing.Panels[second]);
        Assert.Equal(new SkyPoint(30, 40), pointing.Panels[third]);
        Assert.Equal(new SkyPoint(null, null), pointing.Targets[target]);
    }

    [Fact]
    public void APanelWhoseFramesCarryNoCoordinates_IsAbsent_AndAnotherMosaicsFramesDoNotCount()
    {
        var target = NewTarget("NGC 7000", 314.7, 44.3);
        var other = NewTarget("M 31", 10.68, 41.27);
        Frame(target, 1, "Panel 1", null, null);
        Frame(other, 1, null, 10.5, 41.0);
        var mosaic = _repository.Create("North America");
        _repository.IncludeNight(_repository.AddPanel(mosaic, "Panel 1"), target, Night(1), "Panel 1");
        var elsewhere = _repository.Create("Andromeda");
        var andromeda = _repository.AddPanel(elsewhere, "Panel 1");
        _repository.IncludeNight(andromeda, other, Night(1), null);

        var pointing = _query.Get(mosaic);

        Assert.Empty(pointing.Panels);
        Assert.Equal(new[] { target }, pointing.Targets.Keys);
        Assert.Equal(new SkyPoint(10.5, 41.0), _query.Get(elsewhere).Panels[andromeda]);
    }
}
