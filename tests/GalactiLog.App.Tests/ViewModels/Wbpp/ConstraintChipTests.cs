using System.Globalization;
using GalactiLog.App.ViewModels.TargetDetail.Wbpp;
using GalactiLog.Core.Wbpp;
using Xunit;

namespace GalactiLog.App.Tests.ViewModels.Wbpp;

/// <summary>
/// design-spec 12.13's chip lifecycle, Task 3b brief section 8.2: absent to active to held and
/// back, the threshold field's own rules, and the per-metric quick-fill presets.
/// </summary>
public class ConstraintChipTests
{
    private static ConstraintChipViewModel Chip(
        WbppMetric metric,
        out List<WbppMetric> edits,
        IReadOnlyList<ResolvedPreset>? presets = null)
    {
        var recorded = new List<WbppMetric>();
        edits = recorded;
        return new ConstraintChipViewModel(metric, chip => recorded.Add(chip.Metric), presets);
    }

    /// <summary>A fresh chip is absent: a ghost carrying a plus and the metric name, nothing
    /// else.</summary>
    [Fact]
    public void AFreshChip_IsAGhostCarryingAPlusAndTheMetricName()
    {
        var chip = Chip(WbppMetric.Hfr, out var edits);

        Assert.False(chip.IsActive);
        Assert.Equal("+ HFR", chip.GhostText);
        Assert.Null(chip.Constraint);
        Assert.Empty(edits);
    }

    /// <summary>
    /// Clicking an absent chip adds <c>QualityFilter.EmptyConstraintFor</c>: enabled, valueless,
    /// with the comparator the metric's polarity implies.
    /// </summary>
    [Theory]
    [InlineData(WbppMetric.Hfr, ConstraintOp.AtMost)]
    [InlineData(WbppMetric.Ecc, ConstraintOp.AtMost)]
    [InlineData(WbppMetric.Fwhm, ConstraintOp.AtMost)]
    [InlineData(WbppMetric.Stars, ConstraintOp.AtLeast)]
    [InlineData(WbppMetric.Rms, ConstraintOp.AtMost)]
    public void ClickingAnAbsentChip_AddsAnEnabledValuelessConstraintWithThePolaritysComparator(
        WbppMetric metric,
        ConstraintOp expected)
    {
        var chip = Chip(metric, out var edits);

        chip.EnableCommand.Execute(null);

        Assert.True(chip.IsActive);
        Assert.Null(chip.Value);
        Assert.Equal(expected, chip.Comparator.Op);
        Assert.NotNull(chip.Constraint);
        Assert.Equal(new RawConstraint(metric, expected, null, true), chip.Constraint);
        Assert.Single(edits);
    }

    /// <summary>Typing a threshold sets the value, at the metric's own decimals and in invariant
    /// culture.</summary>
    [Fact]
    public void TypingAThreshold_SetsTheValue()
    {
        var chip = Chip(WbppMetric.Hfr, out var edits);
        chip.EnableCommand.Execute(null);

        chip.ThresholdText = "2.5";

        Assert.Equal(2.5d, chip.Value);
        Assert.Equal(new RawConstraint(WbppMetric.Hfr, ConstraintOp.AtMost, 2.5d, true), chip.Constraint);
        Assert.Equal(2, edits.Count);
    }

    /// <summary>
    /// Spec 12.13: the button "disables the constraint without deleting it: the chip drops back to
    /// a ghost that still shows its held value, and clicking it again restores that value rather
    /// than starting over."
    /// </summary>
    /// <remarks>Fails when the disable button deletes the constraint, so the user's threshold is
    /// gone the moment they turn a gate off and back on, which reads as the panel losing their
    /// settings.</remarks>
    [Fact]
    public void TheDisableButton_LeavesTheConstraintInPlaceWithItsValue_AndAClickRestoresIt()
    {
        var chip = Chip(WbppMetric.Hfr, out _);
        chip.EnableCommand.Execute(null);
        chip.ThresholdText = "2.5";

        chip.DisableCommand.Execute(null);

        Assert.False(chip.IsActive);
        Assert.Equal(2.5d, chip.Value);
        Assert.Equal(new RawConstraint(WbppMetric.Hfr, ConstraintOp.AtMost, 2.5d, false), chip.Constraint);

        // The ghost still shows its held comparator and value.
        Assert.Equal("HFR at most 2.50", chip.GhostText);

        chip.EnableCommand.Execute(null);

        Assert.True(chip.IsActive);
        Assert.Equal(2.5d, chip.Value);
        Assert.Equal("2.5", chip.ThresholdText);
    }

    /// <summary>A held chip with no value yet shows the plus and the name, not an empty
    /// comparison.</summary>
    [Fact]
    public void AHeldChipWithNoValue_ShowsThePlusAndTheName()
    {
        var chip = Chip(WbppMetric.Hfr, out _);
        chip.EnableCommand.Execute(null);
        chip.DisableCommand.Execute(null);

        Assert.Equal("+ HFR", chip.GhostText);
    }

    /// <summary>
    /// Spec 12.13: "Emptying the threshold field returns the chip to valueless rather than pinning
    /// the last number typed."
    /// </summary>
    [Fact]
    public void EmptyingTheThresholdField_PublishesNullRatherThanPinningTheLastNumber()
    {
        var chip = Chip(WbppMetric.Hfr, out var edits);
        chip.EnableCommand.Execute(null);
        chip.ThresholdText = "2.5";
        var before = edits.Count;

        chip.ThresholdText = "";

        Assert.Null(chip.Value);
        Assert.Equal(new RawConstraint(WbppMetric.Hfr, ConstraintOp.AtMost, null, true), chip.Constraint);
        Assert.Equal(before + 1, edits.Count);
    }

    /// <summary>A non-numeric entry leaves the held value alone and the text as the user typed it,
    /// so the field can be corrected in place, and it publishes nothing.</summary>
    [Fact]
    public void ANonNumericEntry_LeavesTheHeldValueAloneAndPublishesNothing()
    {
        var chip = Chip(WbppMetric.Hfr, out var edits);
        chip.EnableCommand.Execute(null);
        chip.ThresholdText = "2.5";
        var before = edits.Count;

        chip.ThresholdText = "2.5x";

        Assert.Equal(2.5d, chip.Value);
        Assert.Equal("2.5x", chip.ThresholdText);
        Assert.Equal(before, edits.Count);
    }

    /// <summary>Invariant culture on the way in: a comma decimal mark is not a number here, so a
    /// European machine cannot put <c>0,55</c> into a stored threshold.</summary>
    [Fact]
    public void TheThresholdField_ParsesInvariantCulture()
    {
        var chip = Chip(WbppMetric.Ecc, out _);
        chip.EnableCommand.Execute(null);
        chip.ThresholdText = "0.55";

        chip.ThresholdText = "0,65";

        Assert.Equal(0.55d, chip.Value);
        Assert.Equal("0.55", QualityFilter.Format(WbppMetric.Ecc, chip.Value!.Value));
    }

    /// <summary>The comparator select carries spec 12.13's two words, and its option list is one
    /// static list that is never rebuilt under a two-way selection.</summary>
    [Fact]
    public void TheComparatorSelect_CarriesTheTwoWords_OnOneListThatIsNeverRebuilt()
    {
        var first = Chip(WbppMetric.Hfr, out _);
        var second = Chip(WbppMetric.Stars, out _);

        Assert.Equal(["at most", "at least"], ConstraintChipViewModel.Comparators.Select(option => option.Label));
        Assert.Same(ConstraintChipViewModel.Comparators, first.ComparatorOptions);
        Assert.Same(first.ComparatorOptions, second.ComparatorOptions);
        Assert.Contains(first.Comparator, ConstraintChipViewModel.Comparators);
    }

    /// <summary>Moving the comparator publishes one edit.</summary>
    [Fact]
    public void MovingTheComparator_PublishesOneEdit()
    {
        var chip = Chip(WbppMetric.Hfr, out var edits);
        chip.EnableCommand.Execute(null);
        var before = edits.Count;

        chip.Comparator = ConstraintChipViewModel.Comparators.Single(option => option.Op == ConstraintOp.AtLeast);

        Assert.Equal(ConstraintOp.AtLeast, chip.Constraint!.Op);
        Assert.Equal(before + 1, edits.Count);
    }

    private static IReadOnlyList<ResolvedPreset> Cells(params (PresetStep Step, double Value, PresetOrigin Origin)[] cells)
        => [.. cells.Select(cell => new ResolvedPreset(cell.Step, cell.Value, cell.Origin))];

    private static readonly IReadOnlyList<ResolvedPreset> EccDefaults =
        Cells(
            (PresetStep.Strict, 0.55, PresetOrigin.Default),
            (PresetStep.Balanced, 0.65, PresetOrigin.Default),
            (PresetStep.Relaxed, 0.75, PresetOrigin.Default));

    private static void SetComparator(ConstraintChipViewModel chip, ConstraintOp op)
        => chip.Comparator = ConstraintChipViewModel.Comparators.Single(option => option.Op == op);

    /// <summary>
    /// A chip carries exactly the presets it was handed, whatever the metric: no metric is special
    /// any more, and a chip handed none shows no preset buttons.
    /// </summary>
    [Fact]
    public void AChip_CarriesTheResolvedPresetsItWasGiven_AndNoneByDefault()
    {
        var ecc = Chip(WbppMetric.Ecc, out _, EccDefaults);

        Assert.True(ecc.HasPresets);
        Assert.Equal([0.55, 0.65, 0.75], ecc.Presets.Select(preset => preset.Value));
        Assert.Equal(["Strict 0.55", "Balanced 0.65", "Relaxed 0.75"], ecc.Presets.Select(preset => preset.Caption));

        foreach (var metric in Enum.GetValues<WbppMetric>())
        {
            var none = Chip(metric, out _);
            Assert.False(none.HasPresets);
            Assert.Empty(none.Presets);
        }
    }

    /// <summary>Presets arrive per metric, so the other four chips can carry them too, and
    /// captions follow each metric's own decimals (Stars has none).</summary>
    [Fact]
    public void EveryMetric_CanCarryPresets_AtItsOwnDecimals()
    {
        var hfr = Chip(WbppMetric.Hfr, out _, Cells((PresetStep.Strict, 1.97, PresetOrigin.History), (PresetStep.Relaxed, 2.5, PresetOrigin.Entered)));
        var stars = Chip(WbppMetric.Stars, out _, Cells((PresetStep.Balanced, 150, PresetOrigin.Entered)));

        Assert.Equal(["Strict 1.97", "Relaxed 2.50"], hfr.Presets.Select(preset => preset.Caption));
        Assert.Equal(["Balanced 150"], stars.Presets.Select(preset => preset.Caption));
    }

    /// <summary>Fewer than three cells is legal: the chip shows only those.</summary>
    [Fact]
    public void FewerThanThreeCells_ShowOnlyThose()
    {
        var chip = Chip(WbppMetric.Fwhm, out _, Cells((PresetStep.Balanced, 2.4, PresetOrigin.History)));

        Assert.Single(chip.Presets);
        Assert.Equal("Balanced 2.40", chip.Presets[0].Caption);
    }

    /// <summary>Each button names where its figure came from.</summary>
    [Fact]
    public void EachPreset_HasATooltipNamingItsOrigin()
    {
        var chip = Chip(
            WbppMetric.Hfr,
            out _,
            Cells(
                (PresetStep.Strict, 1.5, PresetOrigin.History),
                (PresetStep.Balanced, 2.0, PresetOrigin.History),
                (PresetStep.Relaxed, 2.5, PresetOrigin.History)));
        var entered = Chip(WbppMetric.Ecc, out _, Cells((PresetStep.Strict, 0.5, PresetOrigin.Entered)));
        var fixedLadder = Chip(WbppMetric.Ecc, out _, EccDefaults);

        Assert.Equal(
            [
                "From this rig's history: median + 1.5 MAD across the filters in this export",
                "From this rig's history: median + 3 MAD across the filters in this export",
                "From this rig's history: median + 4.5 MAD across the filters in this export",
            ],
            chip.Presets.Select(preset => preset.Tooltip));
        Assert.Equal("Entered in Settings", entered.Presets[0].Tooltip);
        Assert.All(fixedLadder.Presets, preset => Assert.Equal("Default", preset.Tooltip));
        Assert.Equal(PresetOrigin.Default, fixedLadder.Presets[0].Origin);
    }

    /// <summary>Each preset sets the value and the comparator together and is lit only while both
    /// match.</summary>
    [Fact]
    public void APreset_SetsTheValueAndTheComparatorTogether_AndIsLitOnlyWhileBothMatch()
    {
        var chip = Chip(WbppMetric.Ecc, out var edits, EccDefaults);
        chip.EnableCommand.Execute(null);
        SetComparator(chip, ConstraintOp.AtLeast);
        var balanced = chip.Presets[1];

        chip.ApplyPresetCommand.Execute(balanced);

        Assert.Equal(0.65d, chip.Value);
        Assert.Equal(ConstraintOp.AtMost, chip.Comparator.Op);
        Assert.True(balanced.IsActive);
        Assert.All(chip.Presets.Where(preset => preset != balanced), preset => Assert.False(preset.IsActive));
        Assert.Equal("0.65", chip.ThresholdText);
        Assert.NotEmpty(edits);

        // The same value under the other comparator is not the current pair.
        SetComparator(chip, ConstraintOp.AtLeast);
        Assert.All(chip.Presets, preset => Assert.False(preset.IsActive));
    }

    /// <summary>Stars is higher-is-better, so its preset sets at least, and it is lit only under
    /// at least.</summary>
    [Fact]
    public void AStarsPreset_SetsAtLeast_AndIsLitOnlyUnderAtLeast()
    {
        var chip = Chip(WbppMetric.Stars, out _, Cells((PresetStep.Strict, 300, PresetOrigin.Entered), (PresetStep.Balanced, 200, PresetOrigin.Entered)));
        chip.EnableCommand.Execute(null);
        Assert.Equal(ConstraintOp.AtLeast, chip.Comparator.Op);
        SetComparator(chip, ConstraintOp.AtMost);

        chip.ApplyPresetCommand.Execute(chip.Presets[0]);

        Assert.Equal(300d, chip.Value);
        Assert.Equal(ConstraintOp.AtLeast, chip.Comparator.Op);
        Assert.Equal("300", chip.ThresholdText);
        Assert.True(chip.Presets[0].IsActive);
        Assert.False(chip.Presets[1].IsActive);

        // 300 under at most is not the Stars pair.
        SetComparator(chip, ConstraintOp.AtMost);
        Assert.All(chip.Presets, preset => Assert.False(preset.IsActive));
    }

    /// <summary>Lit state per polarity: the lower-is-better metrics are lit under at most only.</summary>
    [Theory]
    [InlineData(WbppMetric.Hfr, ConstraintOp.AtMost, true)]
    [InlineData(WbppMetric.Hfr, ConstraintOp.AtLeast, false)]
    [InlineData(WbppMetric.Fwhm, ConstraintOp.AtMost, true)]
    [InlineData(WbppMetric.Rms, ConstraintOp.AtMost, true)]
    [InlineData(WbppMetric.Rms, ConstraintOp.AtLeast, false)]
    [InlineData(WbppMetric.Stars, ConstraintOp.AtLeast, true)]
    [InlineData(WbppMetric.Stars, ConstraintOp.AtMost, false)]
    public void ThePresetIsLit_OnlyUnderThePolaritysComparator(WbppMetric metric, ConstraintOp op, bool lit)
    {
        var chip = Chip(metric, out _, Cells((PresetStep.Strict, 2d, PresetOrigin.Entered)));

        chip.Adopt(new RawConstraint(metric, op, 2d, true));

        Assert.Equal(lit, chip.Presets[0].IsActive);
    }

    /// <summary>
    /// A click on the preset that is already lit publishes nothing, because neither the comparator
    /// nor the value moved.
    /// </summary>
    /// <remarks>Fails when <c>ApplyPreset</c> publishes unconditionally: the panel answers an edit
    /// by clearing every row override and queueing a settings write, so a click on a button that
    /// changes nothing would silently cost the user every row they had rescued.</remarks>
    [Theory]
    [InlineData(WbppMetric.Ecc)]
    [InlineData(WbppMetric.Stars)]
    public void ClickingTheLitPreset_PublishesNothing(WbppMetric metric)
    {
        var chip = Chip(
            metric,
            out var edits,
            Cells((PresetStep.Strict, 1d, PresetOrigin.Entered), (PresetStep.Balanced, 2d, PresetOrigin.Entered)));
        chip.EnableCommand.Execute(null);
        var balanced = chip.Presets[1];
        chip.ApplyPresetCommand.Execute(balanced);
        var before = edits.Count;

        chip.ApplyPresetCommand.Execute(balanced);

        Assert.Equal(before, edits.Count);
        Assert.True(balanced.IsActive);
        Assert.Equal(2d, chip.Value);

        // A preset that is not the current pair still publishes: the guard is the lit one only.
        chip.ApplyPresetCommand.Execute(chip.Presets[0]);
        Assert.Equal(before + 1, edits.Count);
    }

    /// <summary>A newly added chip still starts valueless: presets are click-to-fill only.</summary>
    [Fact]
    public void APresetIsNeverAutoApplied_AFreshChipStartsValueless()
    {
        var chip = Chip(WbppMetric.Ecc, out _, EccDefaults);

        chip.EnableCommand.Execute(null);

        Assert.Null(chip.Value);
        Assert.Equal("", chip.ThresholdText);
        Assert.All(chip.Presets, preset => Assert.False(preset.IsActive));
    }

    /// <summary>A preset figure printed by the chip is invariant, whatever the running culture
    /// writes a decimal mark as.</summary>
    [Fact]
    public void APresetFigure_IsPrintedInvariant()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var chip = Chip(WbppMetric.Ecc, out _, EccDefaults);

            Assert.Equal(["0.55", "0.65", "0.75"], chip.Presets.Select(preset => preset.ValueText));
            Assert.Equal("Strict 0.55", chip.Presets[0].Caption);
            Assert.Equal(
                "From this rig's history: median + 1.5 MAD across the filters in this export",
                Chip(WbppMetric.Hfr, out _, Cells((PresetStep.Strict, 1d, PresetOrigin.History))).Presets[0].Tooltip);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>Adopting a stored entry publishes nothing, which is what stops a page open from
    /// queueing a write of the value it has just read.</summary>
    [Fact]
    public void Adopt_PublishesNothing()
    {
        var chip = Chip(WbppMetric.Ecc, out var edits, EccDefaults);

        chip.Adopt(new RawConstraint(WbppMetric.Ecc, ConstraintOp.AtMost, 0.55d, true));

        Assert.True(chip.IsActive);
        Assert.Equal(0.55d, chip.Value);
        Assert.Equal("0.55", chip.ThresholdText);
        Assert.True(chip.Presets[0].IsActive);
        Assert.Empty(edits);
    }

    /// <summary>A second click on an already active chip changes nothing, because
    /// <c>RelayCommand.Execute</c> ignores <c>CanExecute</c> and the body repeats the
    /// guard.</summary>
    [Fact]
    public void ASecondClickOnAnActiveChip_DoesNotResetTheValue()
    {
        var chip = Chip(WbppMetric.Hfr, out var edits);
        chip.EnableCommand.Execute(null);
        chip.ThresholdText = "2.5";
        var before = edits.Count;

        chip.EnableCommand.Execute(null);

        Assert.Equal(2.5d, chip.Value);
        Assert.Equal(before, edits.Count);
    }
}
