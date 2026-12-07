using GalactiLog.App.Tests.TestSupport;
using GalactiLog.App.ViewModels.Settings;
using GalactiLog.Core.Wbpp;
using GalactiLog.Data;
using GalactiLog.Data.Queries;
using GalactiLog.Data.Repositories;
using Xunit;

namespace GalactiLog.App.Tests.ViewModels.Settings;

// The Equipment tab's WBPP quality presets section, over a real SettingsStore so the stored
// documents are what the export window will read.
public class WbppPresetsViewModelTests : IDisposable
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(10);

    private const string RigA = "Askar / ASI294";
    private const string RigB = "RC8 / ASI2600";

    private readonly TempDatabase _db = new("galactilog-wbpp-presets");
    private readonly SettingsStore _store;

    private List<LibraryRig> _rigs =
    [
        new(RigA, "Askar", "ASI294", 900),
        new(RigB, "RC8", "ASI2600", 400),
    ];

    private readonly Dictionary<(string?, string?), IReadOnlyList<FilterHistory>> _history = [];
    private readonly List<(string?, string?)> _historyReads = [];
    private int _mutations;

    public WbppPresetsViewModelTests()
    {
        _store = new SettingsStore(new SettingsRepository(_db.ConnectionString));
    }

    public void Dispose() => _db.Dispose();

    private WbppPresetsViewModel Create(Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        var vm = new WbppPresetsViewModel(
            _store.GetGeneral,
            update =>
            {
                Interlocked.Increment(ref _mutations);
                return _store.MutateGeneral(update);
            },
            () => _rigs,
            (telescope, camera) =>
            {
                lock (_historyReads)
                {
                    _historyReads.Add((telescope, camera));
                }

                return _history.GetValueOrDefault((telescope, camera)) ?? [];
            },
            delay: delay ?? ((_, _) => Task.CompletedTask),
            post: action => action());
        vm.PendingLoad?.Wait(Budget);
        vm.PendingHistory?.Wait(Budget);
        return vm;
    }

    private void Store(string rig, params (WbppMetric Metric, double? Strict, double? Balanced, double? Relaxed)[] ladders)
    {
        var presets = new RigPresets(ladders.ToDictionary(
            ladder => ladder.Metric,
            ladder => new PresetLadder(ladder.Strict, ladder.Balanced, ladder.Relaxed)));
        _store.MutateGeneral(general => general with
        {
            WbppQualityPresetsByRigDocument = WbppSettingsRead.WritePresetsForRig(
                general.WbppQualityPresetsByRigDocument, rig, presets),
        });
    }

    private WbppPresetsByRig Stored()
        => WbppSettingsRead.ReadPresetsByRig(_store.GetGeneral().WbppQualityPresetsByRigDocument);

    private static WbppPresetRowViewModel Row(WbppPresetsViewModel vm, WbppMetric metric)
        => vm.Rows.Single(row => row.Metric == metric);

    private static void Settle(WbppPresetsViewModel vm)
    {
        vm.PendingSave.Wait(Budget);
        vm.PendingWrite.Wait(Budget);
    }

    private static FilterHistory Hist(string? filter, WbppMetric metric, double median, double mad, int n = 60, int nights = 4)
        => new(filter, metric, median, mad, n, nights);

    [Fact]
    public void Source_DefaultsToAutomatic_AndEachChoiceRoundTripsThroughTheStore()
    {
        using var vm = Create();
        Assert.Equal(PresetSourceMode.Automatic, vm.SelectedSource.Mode);
        Assert.Equal(PresetSourceMode.Automatic, WbppSettingsRead.ReadPresetSource(_store.GetGeneral().WbppPresetSourceDocument));

        vm.SelectedSource = vm.Sources.Single(option => option.Mode == PresetSourceMode.History);
        Settle(vm);
        Assert.Equal(PresetSourceMode.History, WbppSettingsRead.ReadPresetSource(_store.GetGeneral().WbppPresetSourceDocument));

        vm.SelectedSource = vm.Sources.Single(option => option.Mode == PresetSourceMode.Entered);
        Settle(vm);
        Assert.Equal(PresetSourceMode.Entered, WbppSettingsRead.ReadPresetSource(_store.GetGeneral().WbppPresetSourceDocument));

        using var reopened = Create();
        Assert.Equal(PresetSourceMode.Entered, reopened.SelectedSource.Mode);
    }

    [Fact]
    public void LoadingTheStoredSource_WritesNothing()
    {
        _store.MutateGeneral(general => general with
        {
            WbppPresetSourceDocument = WbppSettingsRead.WritePresetSource(PresetSourceMode.History),
        });
        var before = _mutations;

        using var vm = Create();

        Assert.Equal(PresetSourceMode.History, vm.SelectedSource.Mode);
        Assert.Equal(before, _mutations);
    }

    [Fact]
    public void Rigs_AreTheLibrarysInOrder_ThenAStoredRigTheLibraryNoLongerHolds()
    {
        Store("Gone / Cam", (WbppMetric.Hfr, 2.0, null, null));
        Store(RigB, (WbppMetric.Hfr, 2.5, null, null));

        using var vm = Create();

        Assert.Equal([RigA, RigB, "Gone / Cam"], vm.Rigs.Select(rig => rig.Key));
        Assert.Equal([true, true, false], vm.Rigs.Select(rig => rig.InLibrary));
        Assert.Equal("Gone / Cam (not in the library)", vm.Rigs[2].Label);
        Assert.Equal(RigA, vm.SelectedRig?.Key);

        vm.SelectedRig = vm.Rigs[2];
        Assert.Equal("2.00", Row(vm, WbppMetric.Hfr).Strict.Text);
        Assert.Equal("History: this rig is not in the library", Row(vm, WbppMetric.Hfr).HintText);
    }

    [Fact]
    public void AnEmptyLibrary_IsAnEmptyState_WithNoTable()
    {
        _rigs = [];

        using var vm = Create();

        Assert.True(vm.IsEmpty);
        Assert.False(vm.HasRigs);
        Assert.Empty(vm.Rigs);
    }

    [Fact]
    public void StoredCells_LoadWithQualityFilterPrecision_AndBlankWhereNothingIsStored()
    {
        Store(
            RigA,
            (WbppMetric.Hfr, 2.5, 3.0, null),
            (WbppMetric.Stars, 300, 200, 100),
            (WbppMetric.Ecc, null, 0.65, null));

        using var vm = Create();

        var hfr = Row(vm, WbppMetric.Hfr);
        Assert.Equal("2.50", hfr.Strict.Text);
        Assert.Equal("3.00", hfr.Balanced.Text);
        Assert.Equal("", hfr.Relaxed.Text);

        var stars = Row(vm, WbppMetric.Stars);
        Assert.Equal(["300", "200", "100"], [stars.Strict.Text, stars.Balanced.Text, stars.Relaxed.Text]);

        Assert.Equal("0.65", Row(vm, WbppMetric.Ecc).Balanced.Text);
        Assert.Equal("", Row(vm, WbppMetric.Fwhm).Strict.Text);
        Assert.Equal(["HFR (px)", "FWHM (arcsec)", "RMS (arcsec)", "Ecc", "Stars"], vm.Rows.Select(row => row.Name));
    }

    [Fact]
    public void AValidEdit_SavesThatRigOnly_AndLeavesTheOthersUntouched()
    {
        Store(RigB, (WbppMetric.Fwhm, 3.1, 3.6, 4.1));
        using var vm = Create();

        Row(vm, WbppMetric.Hfr).Balanced.Text = "2.75";
        Settle(vm);

        var stored = Stored();
        Assert.Equal(2.75, stored.For(RigA).For(WbppMetric.Hfr).Balanced);
        Assert.Null(stored.For(RigA).For(WbppMetric.Hfr).Strict);
        Assert.Equal(new PresetLadder(3.1, 3.6, 4.1), stored.For(RigB).For(WbppMetric.Fwhm));
        Assert.False(Row(vm, WbppMetric.Hfr).Balanced.HasError);
    }

    [Fact]
    public void TheDecimalPointIsInvariant_WhateverTheCulture()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
        try
        {
            using var vm = Create();

            Row(vm, WbppMetric.Rms).Strict.Text = "0.85";
            Settle(vm);

            Assert.Equal(0.85, Stored().For(RigA).For(WbppMetric.Rms).Strict);
            Assert.False(Row(vm, WbppMetric.Rms).Strict.HasError);
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    [Fact]
    public void ABlankedCell_ClearsThatCellOnly()
    {
        Store(RigA, (WbppMetric.Hfr, 2.5, 3.0, 3.5));
        using var vm = Create();

        Row(vm, WbppMetric.Hfr).Balanced.Text = "  ";
        Settle(vm);

        Assert.Equal(new PresetLadder(2.5, null, 3.5), Stored().For(RigA).For(WbppMetric.Hfr));
        Assert.False(Row(vm, WbppMetric.Hfr).Balanced.HasError);
    }

    [Fact]
    public void BlankingEveryCell_RemovesTheRigsEntry()
    {
        Store(RigA, (WbppMetric.Hfr, 2.5, null, null));
        Store(RigB, (WbppMetric.Hfr, 2.0, null, null));
        using var vm = Create();

        Row(vm, WbppMetric.Hfr).Strict.Text = "";
        Settle(vm);

        Assert.DoesNotContain(RigA, Stored().Rigs.Keys);
        Assert.Contains(RigB, Stored().Rigs.Keys);
    }

    [Theory]
    [InlineData(WbppMetric.Hfr, "abc")]
    [InlineData(WbppMetric.Hfr, "0")]
    [InlineData(WbppMetric.Fwhm, "-1")]
    [InlineData(WbppMetric.Rms, "NaN")]
    [InlineData(WbppMetric.Ecc, "1.5")]
    [InlineData(WbppMetric.Stars, "-3")]
    public void AnInvalidEntry_StaysOnScreenFlagged_AndIsNotSaved(WbppMetric metric, string text)
    {
        Store(RigA, (metric, 1.0, null, null));
        using var vm = Create();
        var before = _mutations;

        var row = Row(vm, metric);
        row.Strict.Text = text;
        Settle(vm);

        Assert.Equal(text, row.Strict.Text);
        Assert.True(row.Strict.HasError);
        Assert.True(row.HasErrorText);
        Assert.Contains("Not saved", row.ErrorText);
        Assert.Equal(before, _mutations);
        Assert.Equal(1.0, Stored().For(RigA).For(metric).Strict);
    }

    [Fact]
    public void AnInvalidEntry_ClearsItsFlag_WhenItIsCorrected()
    {
        using var vm = Create();
        var row = Row(vm, WbppMetric.Ecc);

        row.Strict.Text = "7";
        Assert.True(row.HasErrorText);

        row.Strict.Text = "0.6";
        Settle(vm);

        Assert.False(row.Strict.HasError);
        Assert.False(row.HasErrorText);
        Assert.Equal(0.6, Stored().For(RigA).For(WbppMetric.Ecc).Strict);
    }

    [Fact]
    public void AnInvalidCell_DoesNotLoseItsLastSavedValue_WhenAnotherCellIsSaved()
    {
        Store(RigA, (WbppMetric.Hfr, 2.5, null, null));
        using var vm = Create();
        var row = Row(vm, WbppMetric.Hfr);

        row.Strict.Text = "oops";
        row.Balanced.Text = "3.5";
        Settle(vm);

        Assert.Equal(new PresetLadder(2.5, 3.5, null), Stored().For(RigA).For(WbppMetric.Hfr));
        Assert.True(row.Strict.HasError);
    }

    [Fact]
    public void RapidTyping_IsCoalescedIntoOneWrite_OfTheLastValue()
    {
        var windows = new List<TaskCompletionSource>();
        using var vm = Create((_, token) =>
        {
            var window = new TaskCompletionSource();
            token.Register(() => window.TrySetCanceled(token));
            windows.Add(window);
            return window.Task;
        });
        var before = _mutations;

        var cell = Row(vm, WbppMetric.Hfr).Strict;
        cell.Text = "2";
        cell.Text = "2.1";
        cell.Text = "2.15";

        Assert.Equal(before, _mutations);
        Assert.Equal(3, windows.Count);
        windows[^1].SetResult();
        Settle(vm);

        Assert.Equal(before + 1, _mutations);
        Assert.Equal(2.15, Stored().For(RigA).For(WbppMetric.Hfr).Strict);
    }

    [Fact]
    public void SwitchingRig_WritesThePendingEditAtOnce_AndReloadsTheTable()
    {
        Store(RigB, (WbppMetric.Hfr, 4.0, null, null));
        _history[("Askar", "ASI294")] = [Hist("L", WbppMetric.Hfr, 2.0, 0.1)];
        _history[("RC8", "ASI2600")] = [Hist("L", WbppMetric.Hfr, 3.0, 0.2)];

        // A window that never closes: only the rig switch can write the edit.
        using var vm = Create((_, token) =>
        {
            var window = new TaskCompletionSource();
            token.Register(() => window.TrySetCanceled(token));
            return window.Task;
        });
        Assert.Equal("History: 2.15 / 2.30 / 2.45 (loosest of all filters)", Row(vm, WbppMetric.Hfr).HintText);

        Row(vm, WbppMetric.Hfr).Strict.Text = "2.2";
        vm.SelectedRig = vm.Rigs.Single(rig => rig.Key == RigB);
        Settle(vm);
        vm.PendingHistory?.Wait(Budget);

        Assert.Equal(2.2, Stored().For(RigA).For(WbppMetric.Hfr).Strict);
        Assert.Equal("4.00", Row(vm, WbppMetric.Hfr).Strict.Text);
        Assert.Equal("", Row(vm, WbppMetric.Hfr).Balanced.Text);
        Assert.Equal("History: 3.30 / 3.60 / 3.90 (loosest of all filters)", Row(vm, WbppMetric.Hfr).HintText);
        Assert.Equal([("Askar", "ASI294"), ("RC8", "ASI2600")], _historyReads);

        vm.SelectedRig = vm.Rigs.Single(rig => rig.Key == RigA);
        Assert.Equal("2.20", Row(vm, WbppMetric.Hfr).Strict.Text);
    }

    [Fact]
    public void TheHistoryHint_TakesTheLoosestOfAllTheRigsFilters_AndSaysSo()
    {
        _history[("Askar", "ASI294")] =
        [
            Hist("L", WbppMetric.Hfr, 2.0, 0.1),
            Hist("R", WbppMetric.Hfr, 2.2, 0.1),
            Hist("Ha", WbppMetric.Hfr, 9.0, 0.1, n: 10),
            Hist("L", WbppMetric.Fwhm, 3.0, 0.2),
            Hist("L", WbppMetric.Rms, 0.6, 0.04),
            Hist("L", WbppMetric.Ecc, 0.5, 0.02),
        ];

        using var vm = Create();

        Assert.Equal("History: 2.35 / 2.50 / 2.65 (loosest of all filters)", Row(vm, WbppMetric.Hfr).HintText);
        Assert.Equal("History: 3.30 / 3.60 / 3.90 (loosest of all filters)", Row(vm, WbppMetric.Fwhm).HintText);
        Assert.Equal("History: 0.66 / 0.72 / 0.78 (loosest of all filters)", Row(vm, WbppMetric.Rms).HintText);
        Assert.Equal("History: 0.53 / 0.56 / 0.59 (loosest of all filters)", Row(vm, WbppMetric.Ecc).HintText);
        Assert.False(Row(vm, WbppMetric.Ecc).HasDefaultText);
    }

    [Fact]
    public void TheHistoryHint_SaysNotEnoughFramesYet_WhenNothingQualifies()
    {
        _history[("Askar", "ASI294")] =
        [
            Hist("L", WbppMetric.Hfr, 2.0, 0.1, n: 49),
            Hist("L", WbppMetric.Fwhm, 3.0, 0.2, nights: 2),
        ];

        using var vm = Create();

        const string expected = "History: not enough frames yet (needs 50 over 3 nights per filter)";
        Assert.Equal(expected, Row(vm, WbppMetric.Hfr).HintText);
        Assert.Equal(expected, Row(vm, WbppMetric.Fwhm).HintText);
        Assert.Equal(expected, Row(vm, WbppMetric.Rms).HintText);
        Assert.False(Row(vm, WbppMetric.Hfr).HasDefaultText);
    }

    [Fact]
    public void Ecc_WithNoHistory_AlsoShowsTheFixedDefault()
    {
        using var vm = Create();

        var ecc = Row(vm, WbppMetric.Ecc);
        Assert.Equal("History: not enough frames yet (needs 50 over 3 nights per filter)", ecc.HintText);
        Assert.Equal("Default: 0.55 / 0.65 / 0.75", ecc.DefaultText);
        Assert.True(ecc.HasDefaultText);
    }

    [Fact]
    public void Stars_HasNoHistory_AndSaysItIsAnAtLeastRow()
    {
        _history[("Askar", "ASI294")] = [Hist("L", WbppMetric.Hfr, 2.0, 0.1)];

        using var vm = Create();

        var stars = Row(vm, WbppMetric.Stars);
        Assert.Equal("Entered values only", stars.HintText);
        Assert.False(stars.HasDefaultText);
        Assert.True(stars.HasNote);
        Assert.Contains("At least", stars.Note);
        Assert.Contains("highest", stars.Note);
        Assert.All(vm.Rows.Where(row => row.Metric != WbppMetric.Stars), row => Assert.False(row.HasNote));
    }

    [Fact]
    public void AFailedHistoryRead_SaysSo_AndTheTableStaysUsable()
    {
        var vm = new WbppPresetsViewModel(
            _store.GetGeneral,
            _store.MutateGeneral,
            () => _rigs,
            (_, _) => throw new InvalidOperationException("boom"),
            delay: (_, _) => Task.CompletedTask,
            post: action => action());
        vm.PendingLoad?.Wait(Budget);
        vm.PendingHistory?.Wait(Budget);
        using var disposable = vm;

        Assert.Equal("History: could not be read", Row(vm, WbppMetric.Hfr).HintText);

        Row(vm, WbppMetric.Hfr).Strict.Text = "2.5";
        Settle(vm);
        Assert.Equal(2.5, Stored().For(RigA).For(WbppMetric.Hfr).Strict);
    }

    [Fact]
    public void Disposing_WritesAnEditStillWaitingOutItsWindow()
    {
        var vm = Create((_, token) =>
        {
            var window = new TaskCompletionSource();
            token.Register(() => window.TrySetCanceled(token));
            return window.Task;
        });

        Row(vm, WbppMetric.Rms).Relaxed.Text = "1.2";
        Assert.Null(Stored().For(RigA).For(WbppMetric.Rms).Relaxed);

        vm.Dispose();

        Assert.Equal(1.2, Stored().For(RigA).For(WbppMetric.Rms).Relaxed);
    }
}
