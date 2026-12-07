using System.Globalization;
using GalactiLog.Core.Wbpp;
using Xunit;

namespace GalactiLog.Core.Tests.Wbpp;

/// <summary><see cref="QualityPresets"/>: the history ladder, the 50 frame and 3 night gate, the
/// loosest-of-filters rule, per cell fall-through and the three source modes.</summary>
public class QualityPresetsTests
{
    private static FilterHistory History(
        string? filter,
        WbppMetric metric,
        double median,
        double mad,
        int n = 100,
        int nights = 5)
        => new(filter, metric, median, mad, n, nights);

    private static RigPresets Entered(WbppMetric metric, double? strict, double? balanced, double? relaxed)
        => new(new Dictionary<WbppMetric, PresetLadder> { [metric] = new(strict, balanced, relaxed) });

    private static IReadOnlyList<ResolvedPreset> Cells(
        IReadOnlyDictionary<WbppMetric, IReadOnlyList<ResolvedPreset>> result,
        WbppMetric metric)
        => result.TryGetValue(metric, out var cells) ? cells : [];

    [Fact]
    public void HistoryLadder_IsMedianPlusOnePointFiveThreeAndFourPointFiveMad()
    {
        var ladder = QualityPresets.HistoryLadder(WbppMetric.Hfr, [History("L", WbppMetric.Hfr, 2.0, 0.1)]);

        Assert.Equal(new PresetLadder(2.15, 2.3, 2.45), ladder);
    }

    [Fact]
    public void HistoryValue_RoundsToTwoDecimals_AndRoundTripsThroughFormat()
    {
        var value = QualityPresets.HistoryValue(History("L", WbppMetric.Fwhm, 2.4137, 0.0713), PresetStep.Balanced);

        // 2.4137 + 3 * 0.0713 = 2.6276
        Assert.Equal(2.63, value);
        Assert.Equal(
            "2.63",
            QualityFilter.Format(WbppMetric.Fwhm, value));
        Assert.Equal(value, double.Parse(QualityFilter.Format(WbppMetric.Fwhm, value), CultureInfo.InvariantCulture));
    }

    [Fact]
    public void HistoryLadder_TakesTheLoosestAcrossQualifyingFilters_PerStep()
    {
        var ladder = QualityPresets.HistoryLadder(
            WbppMetric.Hfr,
            [
                History("L", WbppMetric.Hfr, 2.0, 0.10),
                History("Ha", WbppMetric.Hfr, 1.0, 0.50),
            ]);

        // Ha is looser at every step: 1.75, 2.5, 3.25 against L's 2.15, 2.3, 2.45 -> mixed.
        Assert.Equal(new PresetLadder(2.15, 2.5, 3.25), ladder);
    }

    [Fact]
    public void HistoryLadder_IgnoresNonQualifyingFilters()
    {
        var ladder = QualityPresets.HistoryLadder(
            WbppMetric.Hfr,
            [
                History("L", WbppMetric.Hfr, 2.0, 0.10),
                History("Ha", WbppMetric.Hfr, 9.0, 1.00, n: 49),
                History("OIII", WbppMetric.Hfr, 9.0, 1.00, nights: 2),
            ]);

        Assert.Equal(new PresetLadder(2.15, 2.3, 2.45), ladder);
    }

    [Theory]
    [InlineData(50, 3, true)]
    [InlineData(49, 3, false)]
    [InlineData(50, 2, false)]
    [InlineData(500, 1, false)]
    public void Qualifies_NeedsFiftyFramesFromThreeNights(int n, int nights, bool expected)
        => Assert.Equal(expected, QualityPresets.Qualifies(History("L", WbppMetric.Hfr, 2, 0.1, n, nights)));

    [Fact]
    public void HistoryLadder_IsNullWhenNothingQualifiesOrForStarsOrOtherMetrics()
    {
        Assert.Null(QualityPresets.HistoryLadder(WbppMetric.Hfr, []));
        Assert.Null(QualityPresets.HistoryLadder(WbppMetric.Hfr, [History("L", WbppMetric.Hfr, 2, 0.1, n: 10)]));
        Assert.Null(QualityPresets.HistoryLadder(WbppMetric.Stars, [History("L", WbppMetric.Stars, 2000, 100)]));
        Assert.Null(QualityPresets.HistoryLadder(WbppMetric.Fwhm, [History("L", WbppMetric.Hfr, 2, 0.1)]));
    }

    [Fact]
    public void Resolve_Automatic_EnteredBeatsHistoryBeatsEccDefault_PerCell()
    {
        var result = QualityPresets.Resolve(
            PresetSourceMode.Automatic,
            Entered(WbppMetric.Hfr, 1.1, null, 9.9),
            [History("L", WbppMetric.Hfr, 2.0, 0.1)]);

        Assert.Equal(
            [
                new ResolvedPreset(PresetStep.Strict, 1.1, PresetOrigin.Entered),
                new ResolvedPreset(PresetStep.Balanced, 2.3, PresetOrigin.History),
                new ResolvedPreset(PresetStep.Relaxed, 9.9, PresetOrigin.Entered),
            ],
            Cells(result, WbppMetric.Hfr));
    }

    [Fact]
    public void Resolve_Automatic_EccFallsBackToTheFixedLadderCellByCell()
    {
        var result = QualityPresets.Resolve(PresetSourceMode.Automatic, Entered(WbppMetric.Ecc, null, 0.6, null), []);

        Assert.Equal(
            [
                new ResolvedPreset(PresetStep.Strict, 0.55, PresetOrigin.Default),
                new ResolvedPreset(PresetStep.Balanced, 0.6, PresetOrigin.Entered),
                new ResolvedPreset(PresetStep.Relaxed, 0.75, PresetOrigin.Default),
            ],
            Cells(result, WbppMetric.Ecc));
    }

    [Fact]
    public void Resolve_Automatic_EccHistoryBeatsTheFixedLadder()
    {
        var result = QualityPresets.Resolve(PresetSourceMode.Automatic, null, [History("L", WbppMetric.Ecc, 0.5, 0.02)]);

        Assert.All(Cells(result, WbppMetric.Ecc), cell => Assert.Equal(PresetOrigin.History, cell.Origin));
        Assert.Equal([0.53, 0.56, 0.59], Cells(result, WbppMetric.Ecc).Select(cell => cell.Value));
    }

    [Fact]
    public void Resolve_OtherMetricsHaveNoDefault_AndNothingAtAll_IsEmpty()
    {
        var result = QualityPresets.Resolve(PresetSourceMode.Automatic, null, []);

        Assert.Equal([WbppMetric.Ecc], result.Keys);
    }

    [Fact]
    public void Resolve_EnteredMode_UsesTypedValuesOnly_NoHistoryNoDefault()
    {
        var result = QualityPresets.Resolve(
            PresetSourceMode.Entered,
            Entered(WbppMetric.Hfr, 1.1, null, null),
            [History("L", WbppMetric.Hfr, 2.0, 0.1), History("L", WbppMetric.Ecc, 0.5, 0.02)]);

        Assert.Equal([new ResolvedPreset(PresetStep.Strict, 1.1, PresetOrigin.Entered)], Cells(result, WbppMetric.Hfr));
        Assert.Equal([WbppMetric.Hfr], result.Keys);
    }

    [Fact]
    public void Resolve_HistoryMode_IgnoresTypedValuesAndTheEccDefault()
    {
        var result = QualityPresets.Resolve(
            PresetSourceMode.History,
            Entered(WbppMetric.Hfr, 1.1, 1.2, 1.3),
            [History("L", WbppMetric.Hfr, 2.0, 0.1)]);

        Assert.All(Cells(result, WbppMetric.Hfr), cell => Assert.Equal(PresetOrigin.History, cell.Origin));
        Assert.Equal([2.15, 2.3, 2.45], Cells(result, WbppMetric.Hfr).Select(cell => cell.Value));
        Assert.False(result.ContainsKey(WbppMetric.Ecc));
    }

    [Theory]
    [InlineData(PresetSourceMode.Automatic, true)]
    [InlineData(PresetSourceMode.Entered, false)]
    [InlineData(PresetSourceMode.History, false)]
    public void Resolve_EccDefaultAppliesOnlyInAutomatic(PresetSourceMode mode, bool expected)
        => Assert.Equal(expected, QualityPresets.Resolve(mode, null, []).ContainsKey(WbppMetric.Ecc));

    [Theory]
    [InlineData(PresetSourceMode.Automatic)]
    [InlineData(PresetSourceMode.Entered)]
    [InlineData(PresetSourceMode.History)]
    public void Resolve_StarsComeFromEnteredValuesOnly(PresetSourceMode mode)
    {
        var result = QualityPresets.Resolve(
            mode,
            Entered(WbppMetric.Stars, 800, 500, 300),
            [History("L", WbppMetric.Stars, 1000, 100)]);

        Assert.Equal(mode != PresetSourceMode.History, result.ContainsKey(WbppMetric.Stars));
        Assert.All(Cells(result, WbppMetric.Stars), cell => Assert.Equal(PresetOrigin.Entered, cell.Origin));
    }

    [Fact]
    public void Resolve_DropsInvalidEnteredValues_SoTheNextSourceFillsTheCell()
    {
        var result = QualityPresets.Resolve(
            PresetSourceMode.Automatic,
            Entered(WbppMetric.Ecc, 1.5, double.NaN, -1),
            []);

        Assert.All(Cells(result, WbppMetric.Ecc), cell => Assert.Equal(PresetOrigin.Default, cell.Origin));
    }

    [Theory]
    [InlineData(WbppMetric.Hfr, 0.0, false)]
    [InlineData(WbppMetric.Hfr, 0.01, true)]
    [InlineData(WbppMetric.Fwhm, -1.0, false)]
    [InlineData(WbppMetric.Rms, double.PositiveInfinity, false)]
    [InlineData(WbppMetric.Ecc, 1.0, true)]
    [InlineData(WbppMetric.Ecc, 1.01, false)]
    [InlineData(WbppMetric.Ecc, 0.0, false)]
    [InlineData(WbppMetric.Stars, 0.0, true)]
    [InlineData(WbppMetric.Stars, -1.0, false)]
    public void IsValidEntered_FollowsEachMetricsRange(WbppMetric metric, double value, bool expected)
        => Assert.Equal(expected, QualityPresets.IsValidEntered(metric, value));

    [Fact]
    public void Resolve_NeverTouchesEmptyConstraint()
    {
        Assert.Null(QualityFilter.EmptyConstraintFor(WbppMetric.Ecc).Value);
        Assert.Equal(new PresetLadder(0.55, 0.65, 0.75), QualityPresets.EccentricityDefault);
    }
}
