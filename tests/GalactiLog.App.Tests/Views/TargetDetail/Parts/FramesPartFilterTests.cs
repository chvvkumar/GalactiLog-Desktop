using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GalactiLog.App.Tests.TestSupport;
using GalactiLog.App.Tests.ViewModels;
using GalactiLog.App.ViewModels.TargetDetail;
using GalactiLog.App.Views.TargetDetail.Parts;
using GalactiLog.Data.Queries;
using Xunit;
using static GalactiLog.App.Tests.Views.TargetDetail.Parts.NightPartsTestKit;
using static GalactiLog.App.Tests.Views.TargetDetail.Parts.ThumbnailKit;
using Cards = GalactiLog.App.Tests.TestSupport.SessionCardViewModelTestFactory;
using Page = GalactiLog.App.Tests.TestSupport.TargetDetailViewModelTestFactory;

namespace GalactiLog.App.Tests.Views.TargetDetail.Parts;

// P24 R6 and R22: the frames strip's Filter segment, the per-metric outlier pills in their row
// and behind the compact form's one button, the rig pills and Clear filters.
public class FramesPartFilterTests
{
    /// <summary>Six frames carrying an HFR, an eccentricity and a FWHM and nothing else: two
    /// flagged HFR outliers, one an eccentricity outlier, no FWHM outlier. So the night has three
    /// pills with three different counts and lacks the Stars and RMS pills. With rig names, the
    /// frames alternate between them so the table is multi-rig. With every metric, the frames also
    /// carry a star count and a guiding RMS, three of each flagged, so the night has all five
    /// pills.</summary>
    private static IReadOnlyList<FrameRow> FlaggedFrames(DateOnly date, string[]? rigs = null, bool everyMetric = false)
        => [.. Enumerable.Range(0, 6).Select(i => FrameTableViewModelTests.Frame(
            fileName: $"frame_{i:000}.fits",
            captureDate: date.ToDateTime(new TimeOnly(21, 0)).AddMinutes(i),
            filterUsed: "Ha",
            exposureTime: 300d,
            medianHfr: 2d + (i * 0.01d),
            eccentricity: 0.4d,
            fwhm: 2.1d,
            detectedStars: everyMetric ? 400 + i : null,
            guidingRmsArcsec: everyMetric ? 0.6d : null,
            isHfrOutlier: i < 2,
            isEccentricityOutlier: i == 5,
            isStarsOutlier: everyMetric && i < 3,
            isGuidingRmsOutlier: everyMetric && i >= 3,
            rig: rigs?[i % rigs.Length]))];

    private static (FramesPart Part, Cards.Harness Harness, FrameTableViewModel Table) Host(
        IReadOnlyList<FrameRow>? frames = null, bool compact = false, string[]? rigs = null, double width = 1600,
        bool fit = false, bool everyMetric = false)
    {
        var date = Page.LastSession;
        frames ??= FlaggedFrames(date, rigs, everyMetric);
        var harness = Cards.Create(detail: Cards.PopulatedDetail(sessionDate: date, insights: []) with { Frames = frames });
        var table = Table(frames, harness.TargetPage);
        harness.FrameTableResult = table;
        harness.Card.IsExpanded = true;
        harness.Settle();

        var part = new FramesPart { DataContext = harness.Card, IsCompact = compact };
        if (fit)
        {
            GalactiLog.App.Views.TargetDetail.Layouts.FramesColumn.Apply(part, width);
        }

        Show(part, width);
        Dispatcher.UIThread.RunJobs();
        return (part, harness, table);
    }

    /// <summary>A night on the named rigs with three outlier pills and their flagged frames, or
    /// all five: the widest the Filter segment gets, the shape the layout pins measure.</summary>
    internal static (FramesPart Part, Cards.Harness Harness, FrameTableViewModel Table) TwoRigHost(
        string[]? rigs, bool compact, double width, bool fit = false, bool everyMetric = false)
        => Host(null, compact, rigs, width, fit, everyMetric);

    private static bool Shown(FramesPart part, string name)
        => part.NamedOrNull<Control>(name) is { } control && control.IsEffectivelyVisible && part.GetVisualDescendants().Contains(control);

    /// <summary>The outlier pills of the row, in their drawn order.</summary>
    internal static IReadOnlyList<ToggleButton> Pills(Control part)
        => part.NamedOrNull<ItemsControl>("OutlierPillRow") is { } row ? [.. row.GetVisualDescendants().OfType<ToggleButton>()] : [];

    private static ToggleButton Pill(Control part, string metric)
        => Assert.Single(Pills(part), pill => pill.Content is string label && label.StartsWith(metric + " ", StringComparison.Ordinal));

    /// <summary>The compact form's button and, once a press has opened its flyout, the toggles the
    /// flyout lists.</summary>
    private static Button Menu(Control part) => part.Named<Button>("OutlierMenuButton");

    private static IReadOnlyList<ToggleButton> MenuPills(Control part)
        => [.. part.Named<ItemsControl>("OutlierMenuRow").GetVisualDescendants().OfType<ToggleButton>()];

    private static string MenuText(Control part)
        => string.Join(' ', Menu(part).GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text));

    private static void Click(FramesPart part, Control target)
        => TargetPartHost.Click(Assert.IsAssignableFrom<Window>(TopLevel.GetTopLevel(part)), target);

    [AvaloniaFact]
    public void ThePills_AreOnePerMetricTheNightHas_InColumnOrder_NamedByMetricAndFlaggedCount()
    {
        // Red if a pill is drawn for a metric no frame carries (Stars, RMS here), missing for one
        // the night has, out of column order, its count is not the flagged frames, it repeats the
        // word its group's label already says, or its tip or accessible name loses the full name.
        var (part, harness, _) = Host();
        using var scope = harness;

        Assert.Equal(["HFR 2", "Ecc 1", "FWHM 0"], Pills(part).Select(pill => pill.Content as string));
        Assert.Equal(
            ["HFR outliers (2)", "Ecc outliers (1)", "FWHM outliers (0)"],
            Pills(part).Select(pill => ToolTip.GetTip(pill) as string));
        Assert.Equal(
            ["HFR outliers (2)", "Ecc outliers (1)", "FWHM outliers (0)"],
            Pills(part).Select(AutomationProperties.GetName));
        Assert.All(Pills(part), pill => Assert.True(pill.IsEffectivelyVisible));

        // The label that introduces the group, drawn once and before the first pill.
        var group = part.Named<Control>("OutlierGroup");
        var label = Assert.Single(group.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == "Outliers");
        Assert.True(label.IsEffectivelyVisible, "the group's label is hidden");
        Assert.True(
            label.TranslatePoint(default, part)!.Value.X < Pills(part)[0].TranslatePoint(default, part)!.Value.X,
            "the group's label is not before its first pill");
        Assert.False(Menu(part).IsEffectivelyVisible, "the compact form's button is drawn beside the row");
    }

    [AvaloniaFact]
    public void TheCompactForm_DrawsOneButtonWithEveryFlag_WhoseFlyoutListsThePillsByTheirFullNames()
    {
        // Red if the compact form still draws the row, its button's figure is not every flag of the
        // night, or the flyout misses a pill, renames one or enables the pill with no flagged frame.
        var (part, harness, _) = Host(compact: true, width: 708);
        using var scope = harness;

        Assert.DoesNotContain(Pills(part), pill => pill.IsEffectivelyVisible);
        Assert.True(Shown(part, "OutlierMenuButton"), "the compact form draws no outliers button");
        Assert.Equal("Outliers 3", MenuText(part));

        Click(part, Menu(part));
        Assert.True(Menu(part).Flyout!.IsOpen, "a press on the button did not open its flyout");
        var listed = MenuPills(part);
        Assert.Equal(["HFR outliers (2)", "Ecc outliers (1)", "FWHM outliers (0)"], listed.Select(pill => pill.Content as string));
        Assert.All(listed, pill => Assert.True(pill.IsEffectivelyVisible));
        Assert.False(listed[2].IsEffectivelyEnabled, "the FWHM pill is enabled at a count of 0");
        Assert.True(listed[0].IsEffectivelyEnabled, "the HFR pill is disabled at a count of 2");
    }

    [AvaloniaFact]
    public void TheCompactFormsFlyout_SetsTakesOverAndClearsTheFilter_AndTheButtonNamesTheActivePill()
    {
        // Red if a press on a flyout pill does not reach the table's filter, another does not take
        // it over, the button keeps the night's total while a filter is on, or the flyout's own
        // Clear filters leaves the filter on.
        var (part, harness, table) = Host(compact: true, width: 708);
        using var scope = harness;
        Click(part, Menu(part));
        var listed = MenuPills(part);
        var clear = part.Named<Button>("OutlierMenuClear");
        Assert.False(clear.IsEffectivelyEnabled, "the flyout's Clear filters is enabled with nothing filtered");

        Click(part, listed[0]);
        Assert.Equal(FrameOutlierFilter.Hfr, table.OutlierFilter);
        Assert.Equal(2, table.Rows.Count);
        Assert.True(listed[0].IsChecked);
        Assert.Equal("Outliers HFR 2", MenuText(part));

        Click(part, listed[1]);
        Assert.Equal(FrameOutlierFilter.Eccentricity, table.OutlierFilter);
        Assert.False(listed[0].IsChecked == true, "the HFR pill stays checked after the Ecc pill took the filter");
        Assert.Equal("Outliers Ecc 1", MenuText(part));

        Assert.True(clear.IsEffectivelyEnabled, "the flyout's Clear filters is disabled under the outlier filter");
        Click(part, clear);
        Assert.Equal(FrameOutlierFilter.None, table.OutlierFilter);
        Assert.Equal(6, table.Rows.Count);
        Assert.All(listed, pill => Assert.False(pill.IsChecked == true));
        Assert.Equal("Outliers 3", MenuText(part));
    }

    [AvaloniaFact]
    public void LeavingTheCompactForm_ClosesTheFlyout_AndKeepsTheFilterOnTheRowsPill()
    {
        // Red if the flyout stays open over a part that draws the row again, or the row's pill
        // does not read the filter the flyout set.
        var (part, harness, table) = Host(compact: true, width: 708);
        using var scope = harness;
        Click(part, Menu(part));
        Click(part, MenuPills(part)[0]);
        Assert.Equal(FrameOutlierFilter.Hfr, table.OutlierFilter);

        part.IsCompact = false;
        Dispatcher.UIThread.RunJobs();

        Assert.False(Menu(part).Flyout!.IsOpen, "the flyout stays open in the wide form");
        Assert.False(Menu(part).IsEffectivelyVisible, "the button is drawn in the wide form");
        Assert.True(Pill(part, "HFR").IsEffectivelyVisible && Pill(part, "HFR").IsChecked == true, "the row's HFR pill does not read the filter");
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ANightWithNoMetricValues_DrawsNoPill_NoButton_AndNoClear(bool compact)
    {
        // Red if a pill, the group's label, the compact button or Clear filters is drawn with
        // nothing to filter on a single-rig night.
        var date = Page.LastSession;
        var bare = Enumerable.Range(0, 3).Select(i => FrameTableViewModelTests.Frame(
            fileName: $"bare_{i:000}.fits", captureDate: date.ToDateTime(new TimeOnly(21, 0)).AddMinutes(i))).ToList();
        var (part, harness, _) = Host(bare, compact);
        using var scope = harness;

        Assert.Empty(Pills(part));
        Assert.False(Shown(part, "OutlierGroup"), "the Outliers label is drawn with no pill behind it");
        Assert.False(Shown(part, "OutlierMenuButton"), "the outliers button is drawn with no pill behind it");
        Assert.False(Shown(part, "ClearFiltersButton"), "Clear filters is drawn with nothing to clear on a single-rig night");
    }

    [AvaloniaFact]
    public void APillWhoseCountIsZero_IsDisabled()
    {
        // Red if the FWHM pill, with values but no flagged frame, can be pressed, or a pill with
        // flagged frames cannot.
        var (part, harness, _) = Host();
        using var scope = harness;

        Assert.False(Pill(part, "FWHM").IsEffectivelyEnabled, "the FWHM pill is enabled at a count of 0");
        Assert.True(Pill(part, "HFR").IsEffectivelyEnabled, "the HFR pill is disabled at a count of 2");
    }

    [AvaloniaFact]
    public void ThePills_FollowTheActiveFilter()
    {
        // Red if a pill's checked state does not track the table's filter, including a clear the
        // table performs itself (Escape).
        var (part, harness, table) = Host();
        using var scope = harness;
        var hfr = Pill(part, "HFR");
        var ecc = Pill(part, "Ecc");
        Assert.False(hfr.IsChecked == true || ecc.IsChecked == true, "a pill is checked with no filter");

        harness.Card.ShowOutliersCommand.Execute(FrameOutlierFilter.Hfr);
        Dispatcher.UIThread.RunJobs();
        Assert.True(hfr.IsChecked, "the HFR pill is unchecked while the HFR filter is on");
        Assert.False(ecc.IsChecked == true, "the Ecc pill is checked while the HFR filter is on");

        harness.Card.ShowOutliersCommand.Execute(FrameOutlierFilter.Eccentricity);
        Dispatcher.UIThread.RunJobs();
        Assert.False(hfr.IsChecked == true, "the HFR pill is checked while the Ecc filter is on");
        Assert.True(ecc.IsChecked, "the Ecc pill is unchecked while the Ecc filter is on");

        table.ClearFilterOrSelectionCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(FrameOutlierFilter.None, table.OutlierFilter);
        Assert.False(hfr.IsChecked == true || ecc.IsChecked == true, "a pill stays checked after the table cleared its own filter");
    }

    [AvaloniaFact]
    public void PressingAPill_SetsTheFilter_AndPressingItCheckedClearsIt()
    {
        // Red if a press on the pill does not reach the table's filter, a second press on the
        // checked pill leaves the filter on, or a press on another pill does not take the filter
        // over (one filter at a time).
        var (part, harness, table) = Host();
        using var scope = harness;
        var hfr = Pill(part, "HFR");
        var ecc = Pill(part, "Ecc");

        Click(part, hfr);
        Assert.Equal(FrameOutlierFilter.Hfr, table.OutlierFilter);
        Assert.True(hfr.IsChecked);
        Assert.Equal(2, table.Rows.Count);

        Click(part, ecc);
        Assert.Equal(FrameOutlierFilter.Eccentricity, table.OutlierFilter);
        Assert.False(hfr.IsChecked == true, "the HFR pill stays checked after the Ecc pill took the filter");
        Assert.Single(table.Rows);

        Click(part, ecc);
        Assert.Equal(FrameOutlierFilter.None, table.OutlierFilter);
        Assert.False(ecc.IsChecked == true, "the pill stays checked after the press that cleared the filter");
        Assert.Equal(6, table.Rows.Count);
    }

    [AvaloniaFact]
    public void ClearFilters_IsEnabledByTheOutlierFilterOrAnUncheckedRigPill_AndRestoresBoth()
    {
        // Red if Clear is enabled with nothing filtered, stays disabled under either filter, or
        // leaves the outlier filter on or a rig pill off after a press.
        var (part, harness) = RigHost(card => new FramesPart { DataContext = card }, [RigA, RigB]);
        using var scope = harness;
        var table = harness.Card.FrameTable!;
        var clear = part.Named<Button>("ClearFiltersButton");
        Assert.True(Shown(part, "ClearFiltersButton"), "Clear filters is missing on a two-rig night");
        Assert.Equal("Clear filters", ToolTip.GetTip(clear));
        Assert.Equal("Clear filters", AutomationProperties.GetName(clear));
        Assert.False(clear.IsEffectivelyEnabled, "Clear filters is enabled with nothing filtered");

        harness.Card.ShowOutliersCommand.Execute(FrameOutlierFilter.Hfr);
        Dispatcher.UIThread.RunJobs();
        Assert.True(clear.IsEffectivelyEnabled, "Clear filters is disabled under the outlier filter");

        table.ClearFilterOrSelectionCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(clear.IsEffectivelyEnabled, "Clear filters stays enabled after the table cleared its filter");

        table.RigPills[1].IsSelected = false;
        Dispatcher.UIThread.RunJobs();
        Assert.True(clear.IsEffectivelyEnabled, "Clear filters is disabled with a rig pill off");

        harness.Card.ShowOutliersCommand.Execute(FrameOutlierFilter.Eccentricity);
        Dispatcher.UIThread.RunJobs();
        Click(part, clear);

        Assert.Equal(FrameOutlierFilter.None, table.OutlierFilter);
        Assert.All(table.RigPills, pill => Assert.True(pill.IsSelected));
        Assert.All(part.Named<ItemsControl>("RigPillRow").GetVisualDescendants().OfType<ToggleButton>(), pill => Assert.True(pill.IsChecked));
        Assert.False(clear.IsEffectivelyEnabled, "Clear filters stays enabled after it cleared both");
    }

    [AvaloniaFact]
    public void TheRigPills_SitInTheFilterSegment_NamedByTheirRig_AndASingleRigNightShowsNone()
    {
        // Red if the rig pills left the Filter segment, a pill does not carry its rig's whole name
        // as its text, tip and accessible name, a press does not filter, or a single-rig night
        // draws one.
        var two = RigHost(card => new FramesPart { DataContext = card }, [RigA, RigB]);
        using (two.Harness)
        {
            var row = two.Host.Named<ItemsControl>("RigPillRow");
            Assert.True(row.IsEffectivelyVisible);
            var pills = row.GetVisualDescendants().OfType<ToggleButton>().ToList();
            Assert.Equal(2, pills.Count);
            Assert.Contains(two.Host.Named<Control>("FilterSegment"), row.GetVisualAncestors());
            Assert.Equal([RigA, RigB], pills.Select(pill => pill.GetVisualDescendants().OfType<TextBlock>().Single().Text));
            Assert.Equal([RigA, RigB], pills.Select(pill => ToolTip.GetTip(pill) as string));
            Assert.Equal([RigA, RigB], pills.Select(AutomationProperties.GetName));

            var table = two.Harness.Card.FrameTable!;
            var all = table.Rows.Count;
            Click(two.Host, pills[1]);
            Assert.False(table.RigPills[1].IsSelected, "a press on a rig pill did not uncheck its rig");
            Assert.True(table.Rows.Count < all, "a press on a rig pill left its rig's frames in the table");
        }

        var one = RigHost(card => new FramesPart { DataContext = card }, [RigA]);
        using (one.Harness)
        {
            var row = one.Host.Named<ItemsControl>("RigPillRow");
            Assert.False(row.IsEffectivelyVisible, "a single-rig night draws the rig pill row");
            Assert.Empty(row.GetVisualDescendants().OfType<ToggleButton>());
        }
    }
}
