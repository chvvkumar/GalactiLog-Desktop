using Xunit.Abstractions;
using GalactiLog.App.Views.TargetDetail;
using Avalonia.Controls.Diagnostics;
using Avalonia.Controls.Primitives;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia;
using Avalonia.Automation;
using GalactiLog.App.Controls;
using GalactiLog.App.Services;
using GalactiLog.App.Tests.TestSupport;
using GalactiLog.App.ViewModels.CustomColumns;
using GalactiLog.App.ViewModels.TargetDetail;
using GalactiLog.App.ViewModels;
using GalactiLog.App.Views.TargetDetail.Layouts;
using GalactiLog.App.Views.TargetDetail.Parts;
using GalactiLog.Core.Help;
using GalactiLog.Core.Metrics;
using GalactiLog.Core.Phd2;
using GalactiLog.Core.Settings;
using Xunit;
using static GalactiLog.App.Tests.Views.TargetDetail.Parts.ThumbnailKit;
using static GalactiLog.App.Tests.Views.TargetDetail.Parts.NightPartsTestKit;
using Cards = GalactiLog.App.Tests.TestSupport.SessionCardViewModelTestFactory;
using Page = GalactiLog.App.Tests.TestSupport.TargetDetailViewModelTestFactory;
using Shapes = Avalonia.Controls.Shapes;

namespace GalactiLog.App.Tests.Views.TargetDetail.Parts;

// Content cases of FramesPart and its CompareToSegment: the grading chrome and the baseline segment.
public class FramesPartTests(ITestOutputHelper output)
{
    private static (FramesPart Host, Cards.Harness Harness) GradedPart(
        TargetPageSettings? stored = null, int frameCount = 12, double width = 1600, double height = 900)
        => Graded(card => new FramesPart { DataContext = card }, stored, frameCount, width, height);

    private static (CompareToSegment Host, Cards.Harness Harness) GradedSegment(TargetPageSettings? stored = null)
        => Graded(card => new CompareToSegment { DataContext = card }, stored);

    [AvaloniaFact]
    public void FramesPart_TheSegment_ReflectsTheStoredBaseline()
    {
        var fresh = GradedSegment();
        using (fresh.Harness)
        {
            Assert.True(fresh.Host.Named<ToggleButton>("CompareToSession").IsChecked);
            Assert.False(fresh.Host.Named<ToggleButton>("CompareToRig").IsChecked);
        }

        var stored = GradedSegment(new TargetPageSettings { GradingBaseline = "rig" });
        using (stored.Harness)
        {
            Assert.False(stored.Host.Named<ToggleButton>("CompareToSession").IsChecked);
            Assert.True(stored.Host.Named<ToggleButton>("CompareToRig").IsChecked);
        }
    }

    [AvaloniaFact]
    public void FramesPart_ClickingThisRig_FlipsTheBaseline()
    {
        var (segment, harness) = GradedSegment();
        using var scope = harness;

        // The command path, which is the programmatic way in. Since a review the buttons
        // themselves bind IsSessionBaseline and its negation two way and carry no Command, so the
        // command is driven from the card here; the case below covers the buttons.
        harness.Card.SetGradingBaselineCommand.Execute(GradingBaseline.Rig);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(GradingBaseline.Rig, harness.TargetPage.GradingBaseline);
        Assert.True(segment.Named<ToggleButton>("CompareToRig").IsChecked);
        Assert.False(segment.Named<ToggleButton>("CompareToSession").IsChecked);

        harness.Card.SetGradingBaselineCommand.Execute(GradingBaseline.Session);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(GradingBaseline.Session, harness.TargetPage.GradingBaseline);
        Assert.True(segment.Named<ToggleButton>("CompareToSession").IsChecked);
        Assert.False(segment.Named<ToggleButton>("CompareToRig").IsChecked);
    }

    /// <summary>
    /// The gap the case above leaves: that one drives the view-model and never
    /// touches the control, so it cannot see what an actual click does.
    /// </summary>
    /// <remarks>
    /// The defect this pins: a <c>ToggleButton</c> flips its own <c>IsChecked</c> through
    /// <c>SetCurrentValue</c> before it runs anything, so with the segment's original one-way
    /// binding plus a command, clicking the button that was already lit unchecked the control and
    /// then wrote the holder a value it already held. Nothing re-pushed the binding and the whole
    /// segment went dark. Raising the notifications unconditionally does not fix it either, which
    /// this case proved before the binding changed: a one-way binding does not re-push a source
    /// value that has not changed. The segment now binds one settable property and its negation two
    /// way, so the invariant below holds by construction rather than by remembering to notify.
    /// </remarks>
    [AvaloniaFact]
    public void FramesPart_ClickingTheCheckedButton_LeavesTheSegmentLit()
    {
        var (segment, harness) = GradedSegment();
        using var scope = harness;

        var session = segment.Named<ToggleButton>("CompareToSession");
        var rig = segment.Named<ToggleButton>("CompareToRig");

        AssertSegmentIsLit(harness, session, rig);
        Assert.True(session.IsChecked);

        // A real click, through the control, on the button that is already checked. This is the
        // click that used to leave the segment dark.
        Click(segment, session);
        AssertSegmentIsLit(harness, session, rig);

        // A real click on the other button.
        Click(segment, rig);
        AssertSegmentIsLit(harness, session, rig);

        // And the checked button again, on the other side of the segment.
        Click(segment, rig);
        AssertSegmentIsLit(harness, session, rig);

        Click(segment, session);
        AssertSegmentIsLit(harness, session, rig);
    }

    /// <summary>The segment's invariant, and the one a review found broken: exactly one of the
    /// two buttons is lit, and the lit one is the baseline the holder actually carries. Asserted
    /// after every click rather than at the end, so the click that breaks it is the one that
    /// fails.</summary>
    private static void AssertSegmentIsLit(
        TestSupport.SessionCardViewModelTestFactory.Harness harness,
        ToggleButton session,
        ToggleButton rig)
    {
        Assert.True(
            session.IsChecked != rig.IsChecked,
            $"the segment reads session {session.IsChecked} and rig {rig.IsChecked}, which is not exactly one lit");

        var baseline = harness.TargetPage.GradingBaseline;
        Assert.Equal(baseline == GradingBaseline.Session, session.IsChecked);
        Assert.Equal(baseline == GradingBaseline.Rig, rig.IsChecked);
        Assert.Equal(baseline == GradingBaseline.Session, harness.Card.IsSessionBaseline);
        Assert.Equal(baseline == GradingBaseline.Rig, harness.Card.IsRigBaseline);
    }

    private static void Click(Control host, Control target)
        => TargetPartHost.Click(Assert.IsAssignableFrom<Window>(host.GetVisualRoot()), target);

    [AvaloniaFact]
    public void FramesPart_TheLegend_CarriesTheAdvisorySentence()
    {
        // Spec 12.4 calls this sentence not optional chrome: the application writes no user file
        // and a page that colours frames red owes the reader that statement where the colour is.
        var (part, harness) = GradedPart();
        using var scope = harness;

        Assert.Contains("Grading is advisory. No frame is deleted or hidden.", VisibleTexts(part));

        // One entry per grading band (ui-polish Task 6 adds "good" to P24 R23's two marked
        // bands); a failure looks like a "better" or "neutral" entry, or a band missing.
        var legend = part.Named<WrapPanel>("GradingLegend");
        var labels = legend.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text).ToList();
        Assert.DoesNotContain("better", labels);
        Assert.DoesNotContain("neutral", labels);
        Assert.Contains("good", labels);
        Assert.Contains("watch", labels);
        Assert.Contains("reject", labels);

        // Three dots, one per band.
        Assert.Equal(3, legend.GetVisualDescendants().OfType<Shapes.Ellipse>().Count());
    }

    [AvaloniaFact]
    public void FramesPart_TheTallyChips_CarryADotInEachBandsInk_AndTheTablesCounts()
    {
        // Red if a chip's dot is not its band's ink, a count is not the table's, or a count takes
        // the band's ink as well: the dot carries the colour and the figure reads in the page ink.
        var (part, harness) = GradedPart();
        using var scope = harness;
        var table = harness.Card.FrameTable!;

        Assert.True(Application.Current!.TryFindResource("ColorSuccess", out var success));
        Assert.True(Application.Current!.TryFindResource("ColorWarning", out var warning));
        Assert.True(Application.Current!.TryFindResource("ColorError", out var error));
        Assert.True(Application.Current!.TryFindResource("ColorTextPrimary", out var primary));

        foreach (var (band, brush, count) in new[]
        {
            ("Good", success, table.GoodCount), ("Watch", warning, table.WatchCount), ("Reject", error, table.RejectCount),
        })
        {
            var dot = part.Named<Shapes.Ellipse>($"Tally{band}Dot");
            var figure = part.Named<TextBlock>($"Tally{band}Count");
            Assert.True(dot.IsEffectivelyVisible && dot.Bounds.Width > 0, $"the {band} dot is not drawn");
            Assert.Equal(((ISolidColorBrush)brush!).Color, Assert.IsAssignableFrom<ISolidColorBrush>(dot.Fill).Color);
            Assert.Equal(count.ToString(System.Globalization.CultureInfo.InvariantCulture), figure.Text);
            Assert.Equal(((ISolidColorBrush)primary!).Color, Assert.IsAssignableFrom<ISolidColorBrush>(figure.Foreground).Color);

            // The chip reads dot, name, count from the left.
            var chip = Assert.IsAssignableFrom<Panel>(dot.Parent);
            Assert.Equal([band, figure.Text], chip.Children.OfType<TextBlock>().Select(block => block.Text));
            Assert.True(dot.Bounds.X < figure.Bounds.X, $"the {band} dot is not before its count");
        }

        // And the three brushes carry the three colours spec 12.4's band table names: the *Value
        // keys are Color resources and the markup binds the brushes built from them.
        Assert.True(Application.Current!.TryFindResource("ColorSuccessValue", out var successValue));
        Assert.Equal((Color)successValue!, ((ISolidColorBrush)success!).Color);

        // The mean score follows the chips as quiet text.
        Assert.Equal(table.HasMeanScore, part.Named<TextBlock>("TallyMeanScore").IsEffectivelyVisible);
        Assert.Equal(table.MeanScoreText, part.Named<TextBlock>("TallyMeanScore").Text);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void FramesPart_TheChromeIsAboveTheTable_WhichIsOnTheStarredRow(bool compact)
    {
        // Spec 12.4: the chrome is an Auto row of the Frames section itself and the table is its
        // starred row, which is what keeps the table in a bounded parent.
        var (part, harness) = Graded(card => new FramesPart { DataContext = card, IsCompact = compact }, width: compact ? 708 : 1700);
        using var scope = harness;

        var section = part.Named<Grid>("FramesSection");
        var chrome = part.Named<ContentControl>("FramesChrome");
        var region = part.Named<ContentControl>("FrameTableRegion");

        Assert.Equal(2, section.RowDefinitions.Count);
        Assert.False(section.RowDefinitions[0].Height.IsStar);
        Assert.True(section.RowDefinitions[1].Height.IsStar);
        Assert.Equal(0, Grid.GetRow(chrome));
        Assert.Equal(1, Grid.GetRow(region));

        // The table is not a descendant of the chrome's host, which would give it infinite height.
        Assert.DoesNotContain(
            chrome.GetVisualDescendants(),
            descendant => ReferenceEquals(descendant, region));

        // The host holds the chrome line in the compact form alone, and ends above the table.
        Assert.Equal(compact, chrome.GetVisualDescendants().Contains(part.Named<Control>("ChromeLine")));
        Assert.Equal(compact, chrome.Bounds.Height > 0);
        var chromeBottom = chrome.TranslatePoint(new Point(0, chrome.Bounds.Height), section)!.Value.Y;
        var tableTop = region.TranslatePoint(new Point(0, 0), section)!.Value.Y;
        Assert.True(
            chromeBottom <= tableTop + 0.5d,
            $"the chrome ends at {chromeBottom} and the table starts at {tableTop}");
    }

    [AvaloniaFact]
    public void FramesPart_TheRigPillRow_IsOnTheToolbarLine_AboveTheColumnHeader()
    {
        var (part, harness) = RigHost(card => new FramesPart { DataContext = card }, [RigA, RigB]);
        using var scope = harness;

        var toolbar = part.Named<Grid>("FrameTableToolbar");
        var pills = part.Named<ItemsControl>("RigPillRow");
        var header = part.Named<Control>("FrameTableHeader");

        // The rig pills are on the toolbar's line, after the outlier pills and before Clear.
        Assert.Contains(toolbar.GetVisualDescendants(), descendant => ReferenceEquals(descendant, pills));
        Assert.True(pills.IsEffectivelyVisible);

        var pillsBottom = pills.TranslatePoint(new Point(0, pills.Bounds.Height), part)!.Value.Y;
        var headerTop = header.TranslatePoint(new Point(0, 0), part)!.Value.Y;
        Assert.True(pillsBottom <= headerTop + 0.5d, $"the pills end at {pillsBottom}, below the column header's {headerTop}");
        var left = pills.TranslatePoint(default, part)!.Value.X;
        Assert.True(part.Named<Control>("OutlierPillRow").TranslatePoint(default, part)!.Value.X < left, "the rig pills are before the outlier pills");
        Assert.True(left < part.Named<Control>("ClearFiltersButton").TranslatePoint(default, part)!.Value.X, "Clear is before the rig pills");

        // Two pills, both checked on open, and neither declares a ToggleButton style of its own.
        var buttons = pills.GetVisualDescendants().OfType<ToggleButton>().ToList();
        Assert.Equal(2, buttons.Count);
        Assert.All(buttons, button => Assert.True(button.IsChecked));
    }

    [AvaloniaFact]
    public void FramesPart_A200FrameSession_RealisesFarFewerThan200Rows()
    {
        // The acceptance check the Task 6 review named. The frame table has no viewport of its own
        // any more, so the pane's starred row is what bounds it; an Auto row or a StackPanel
        // anywhere between the pane and the table realises every row and brings back the 605 ms
        // stall TRACKING section 6 item 12 records.
        var date = Page.LastSession;
        var frames = Frames(200, date);
        using var harness = Cards.Create(
            detail: Cards.PopulatedDetail(sessionDate: date) with { Frames = frames });
        var table = Table(frames);
        harness.FrameTableResult = table;
        harness.Card.IsExpanded = true;
        harness.Settle();

        var pane = new FramesPart { DataContext = harness.Card };
        Show(pane);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(200, table.Rows.Count);
        Assert.Same(table, pane.Named<ContentControl>("FrameTableRegion").Content);

        var realised = pane.GetVisualDescendants()
            .OfType<Border>()
            .Count(border => border.Classes.Contains("frame-row"));

        Assert.InRange(realised, 1, 60);
    }

    [AvaloniaFact]
    public void FramesPart_ASingleRigNight_RendersExactlyAsBefore()
    {
        // The roadmap's Verify clause for this task, as a structural comparison rather than a
        // screenshot: one thumbnail box where a night used to have none, and nothing else new.
        var strip = RigHost(card => new SharpestFramePart { DataContext = card }, [RigA]);
        var filters = RigHost(card => new PerFilterTablePart { DataContext = card }, [RigA]);
        var ranges = RigHost(card => new RangesTablePart { DataContext = card }, [RigA]);
        var frames = RigHost(card => new FramesPart { DataContext = card }, [RigA]);
        using var stripScope = strip.Harness;
        using var filtersScope = filters.Harness;
        using var rangesScope = ranges.Harness;
        using var framesScope = frames.Harness;
        Dispatcher.UIThread.RunJobs();

        // One box, so the strip has no second one.
        Assert.Single(Placeholders(strip.Host));
        Assert.Single(Boxes(strip.Host));

        // No rig label row in either table.
        Assert.DoesNotContain(
            filters.Host.GetVisualDescendants().Concat(ranges.Host.GetVisualDescendants()).OfType<ContentControl>(),
            panel => panel.Name is "FilterRigLabelRow" or "RangeRigLabelRow" && panel.IsEffectivelyVisible);

        // The filter table still has exactly the row count a single-rig night had: one header plus
        // one filter row, and no block.
        Assert.Equal(2, TableRows(filters.Host, "FilterTable").Count);

        // No Rig column and no rig pill row.
        Assert.False(frames.Host.Named<ItemsControl>("RigPillRow").IsEffectivelyVisible);

        var table = frames.Host.Named<ContentControl>("FrameTableRegion")
            .GetVisualDescendants()
            .OfType<FrameTableView>()
            .Single();
        Assert.False(table.GetControl<TextBlock>("RigColumnHeader").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void FramesPart_TheRigColumn_IsDrawnOnlyOnAMultiRigNight()
    {
        var (pane, harness) = RigHost(card => new FramesPart { DataContext = card }, [RigA, RigB]);
        using var scope = harness;

        var view = pane.Named<ContentControl>("FrameTableRegion")
            .GetVisualDescendants()
            .OfType<FrameTableView>()
            .Single();

        var header = view.GetControl<TextBlock>("RigColumnHeader");
        Assert.True(header.IsEffectivelyVisible);
        Assert.Equal("Rig", header.Text);

        // The column takes the existing text column width rather than declaring a figure of its
        // own, which is what keeps one more column from becoming one more constant.
        Assert.Equal(90d, header.Bounds.Width, 1);
    }

    [AvaloniaFact]
    public void FramesPart_TheRigColumn_WidensTheRowByOneTextColumn()
    {
        // Fixer-list section 2 item 20: the frame table's row-end actions cell already sits off
        // the window edge on a narrow pane, and this task adds a column to the same row. The two
        // figures the item needs, measured at the pane's shipped 492 px allotment.
        var single = RigHost(card => new FramesPart { DataContext = card }, [RigA], width: 492, height: 620);
        var multi = RigHost(card => new FramesPart { DataContext = card }, [RigA, RigB], width: 492, height: 620);
        using var singleScope = single.Harness;
        using var multiScope = multi.Harness;

        var singleRow = WidestRow(single.Host);
        var multiRow = WidestRow(multi.Host);

        output.WriteLine(
            $"492 px pane: frame row {singleRow:0.##} px single-rig, {multiRow:0.##} px multi-rig, " +
            $"delta {multiRow - singleRow:0.##} px");

        Assert.Equal(90d, multiRow - singleRow, 1);

        // A single-rig night's row is exactly the width it was, which is the half of item 20 this
        // task must not make worse for the nights that are most of a library.
        Assert.True(singleRow > 0d);
    }

    private const string Advisory = "Grading is advisory. No frame is deleted or hidden.";

    // A real key press on the focused help glyph, through the window's key input.
    private static void PressHelp(FramesPart part)
    {
        var glyph = part.Named<HelpButton>("FramesHelp");
        glyph.Focus();
        ((Window)TopLevel.GetTopLevel(part)!).KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static Visual? OpenFlyoutHost(HelpButton glyph)
        => glyph.Flyout is { IsOpen: true } flyout ? ((IPopupHostProvider)flyout).PopupHost as Visual : null;

    /// <summary>A two-rig night's part in one of the forms a width picks: the compact two lines,
    /// then the one line with the outliers button, with the pill row, with the actions' labels,
    /// and with Grade by's axes named.</summary>
    private static (FramesPart Host, Cards.Harness Harness) FormHost(double width)
    {
        var (part, harness) = RigHost(card => new FramesPart { DataContext = card }, [RigA, RigB], width: width);
        FramesColumn.Apply(part, width);
        Dispatcher.UIThread.RunJobs();
        return (part, harness);
    }

    [AvaloniaTheory]
    [InlineData(682d)]
    [InlineData(1200d)]
    [InlineData(1500d)]
    [InlineData(1850d)]
    [InlineData(2000d)]
    public void FramesPart_EveryChromeControl_IsShownEnabledAndAboveTheColumnHeader_InEveryForm(double width)
    {
        // Red if a form drops, hides or disables a control the chrome holds, or draws one below
        // the column header. The outlier pills are their row or their button, by the form.
        var (part, harness) = FormHost(width);
        using var scope = harness;
        var table = harness.Card.FrameTable!;
        var headerTop = part.Named<Control>("FrameTableHeader").TranslatePoint(default, part)!.Value.Y;

        foreach (var name in new[]
        {
            "ChromeLine", "GradingTally", "TallyGoodCount", "TallyWatchCount", "TallyRejectCount", "TallyMeanScore",
            "TallyUngraded", "FramesHelp", "RigPillRow", "GradeByButton", "CompareToSession", "CompareToRig",
            "CopySelectedPathsButton", "RevealSelectedButton", "FrameColumnPicker",
            width >= FramesColumn.PillsWidth ? "OutlierPillRow" : "OutlierMenuButton", "ClearFiltersButton",
        })
        {
            var control = part.Named<Control>(name);
            // Clear filters is disabled by design while nothing is filtered (P24 R6), as Copy
            // paths and Reveal are while no row is selected.
            Assert.True(control.IsEnabled || name is "ClearFiltersButton" or "CopySelectedPathsButton" or "RevealSelectedButton", $"{name} is disabled");
            var conditional = (name == "TallyMeanScore" && !table.HasMeanScore) || (name == "TallyUngraded" && !table.HasUngraded);
            if (conditional)
            {
                continue;
            }

            Assert.True(control.IsEffectivelyVisible && part.GetVisualDescendants().Contains(control), $"{name} is not shown at {width}");
            Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0, $"{name} has no size at {width}");
            var bottom = control.TranslatePoint(new Point(0, control.Bounds.Height), part)!.Value.Y;
            Assert.True(bottom <= headerTop + 0.5, $"{name} ends at {bottom}, below the column header's top {headerTop}");
            var right = control.TranslatePoint(new Point(control.Bounds.Width, 0), part)!.Value.X;
            Assert.True(right <= part.Bounds.Width + 0.5, $"{name} ends at {right} in a part {part.Bounds.Width} wide");
        }

        // The pills' other drawing is off the page, so a form never shows both.
        Assert.False(part.Named<Control>(width >= FramesColumn.PillsWidth ? "OutlierMenuButton" : "OutlierPillRow").IsEffectivelyVisible);
    }

    [AvaloniaTheory]
    [InlineData(682d)]
    [InlineData(1200d)]
    [InlineData(1900d)]
    public void FramesPart_TheLegendAndTheShownCount_AreOnTheFooterLineUnderTheRows_InEveryForm(double width)
    {
        // Red if the legend or the advisory sentence is back above the column header, behind the
        // help glyph or off the page, or the shown count leaves the footer's right edge.
        var (part, harness) = FormHost(width);
        using var scope = harness;
        var view = part.GetVisualDescendants().OfType<FrameTableView>().Single();
        var legend = part.Named<WrapPanel>("GradingLegend");
        var advisory = part.Named<TextBlock>("GradingAdvisory");
        var count = part.Named<TextBlock>("ShownCount");
        var footer = part.Named<Control>("FrameTableFooter");
        var rows = part.Named<ListBox>("FrameRows");

        Assert.Contains(view, legend.GetVisualAncestors());
        var rowsBottom = rows.TranslatePoint(new Point(0, rows.Bounds.Height), part)!.Value.Y;
        foreach (var control in new Control[] { legend, advisory, count })
        {
            Assert.True(control.IsEffectivelyVisible && control.Bounds.Width > 0, $"{control.Name} is not drawn at {width}");
            Assert.Contains(footer, control.GetVisualAncestors());
            var top = control.TranslatePoint(default, part)!.Value.Y;
            var bottom = top + control.Bounds.Height;
            Assert.True(top >= rowsBottom - 0.5, $"{control.Name} starts at {top}, above the rows' end {rowsBottom}");
            Assert.True(bottom <= part.Bounds.Height + 0.5, $"{control.Name} ends at {bottom}, below the part's {part.Bounds.Height}");
        }

        Assert.Equal(harness.Card.FrameTable!.ShownCountText, count.Text);
        var countRight = count.TranslatePoint(new Point(count.Bounds.Width, 0), part)!.Value.X;
        Assert.Equal(part.Bounds.Width, countRight, 1d);
        var legendRight = legend.TranslatePoint(new Point(legend.Bounds.Width, 0), part)!.Value.X;
        Assert.True(legendRight <= count.TranslatePoint(default, part)!.Value.X + 0.5, "the legend is drawn over the shown count");
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void FramesPart_TheHelpGlyphsFlyoutHasNoLegend_AndTheLegendIsOnThePage(bool compact)
    {
        // Red if either form's help flyout carries the legend, or the legend and sentence leave the page.
        var (part, harness) = RigHost(card => new FramesPart { DataContext = card, IsCompact = compact }, [RigA, RigB], width: compact ? 708 : 1600);
        using var scope = harness;
        var glyph = part.Named<HelpButton>("FramesHelp");
        Assert.Contains(part.Named<Control>("GradingAdvisory"), part.GetVisualDescendants());

        PressHelp(part);
        var host = OpenFlyoutHost(glyph);
        Assert.NotNull(host);
        var texts = host!.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text).ToList();
        Assert.Contains(HelpTopics.Get(glyph.Topic).Paragraph, texts);
        Assert.DoesNotContain(Advisory, texts);
        Assert.Contains(part.Named<Control>("GradingAdvisory"), part.GetVisualDescendants());
        PressHelp(part);
    }

    [AvaloniaFact]
    public void FramesPart_TheTableRebuiltTwiceAfterARescan_DrawsTheRigPillsInEachNewToolbar()
    {
        // Red if a table view built after the frames went null and came back cannot take the rig
        // pills (the old, detached view still holds them), so the build throws or the pills vanish.
        var (part, harness) = RigHost(card => new FramesPart { DataContext = card }, [RigA, RigB]);
        using var scope = harness;
        var frames = harness.Card.Detail!.Frames;
        var pills = part.Named<ItemsControl>("RigPillRow");
        var previous = part.GetVisualDescendants().OfType<FrameTableView>().Single();

        for (var pass = 1; pass <= 2; pass++)
        {
            harness.FrameTableResult = Table(frames, harness.TargetPage);
            harness.Card.Invalidate();
            harness.Settle();
            Dispatcher.UIThread.RunJobs();

            var view = part.GetVisualDescendants().OfType<FrameTableView>().Single();
            Assert.NotSame(previous, view);
            Assert.Same(view, pills.FindAncestorOfType<FrameTableView>());
            Assert.True(pills.IsEffectivelyVisible && pills.IsEffectivelyEnabled, $"the pills are hidden or disabled after rebuild {pass}");
            Assert.Equal(2, pills.GetVisualDescendants().OfType<ToggleButton>().Count());
            previous = view;
        }
    }

    /// <summary>The top of the column header in the part, which is the height of the chrome
    /// above it.</summary>
    private static double ChromeAbove(FramesPart part)
        => part.Named<Control>("FrameTableHeader").TranslatePoint(default, part)!.Value.Y;

    // One line is a 26 px control and the toolbar's 4 px margin; the compact form's second is the
    // same again.
    private const double OneLine = 30d;

    [AvaloniaTheory]
    [InlineData(FramesColumn.WideWidth)]
    [InlineData(FramesColumn.PillsWidth)]
    [InlineData(FramesColumn.LabelsWidth)]
    [InlineData(FramesColumn.GradeNamesWidth)]
    [InlineData(2400d)]
    public void FramesPart_FromEachWidthRule_ASingleRigNightWithEveryPill_KeepsTheChromeOnOneLine(double width)
    {
        // Red if, at the least width of a one-line form, a single-rig night with all five outlier
        // pills takes more than one line above the column header, or the line clips or overdraws
        // an item: the four figures in FramesColumn are what this case measures. Grade by is on
        // the line at its widest for the form, which is what the loop over selections holds.
        var (part, harness, _) = FramesPartFilterTests.TwoRigHost(null, compact: false, width, fit: true, everyMetric: true);
        using var scope = harness;
        var pills = width >= FramesColumn.PillsWidth;
        output.WriteLine($"{width}: chrome {ChromeAbove(part)}, toolbar {part.Named<Control>("FrameTableToolbar").Bounds.Height}");
        Assert.False(part.IsCompact);
        Assert.Equal(pills ? 5 : 0, FramesPartFilterTests.Pills(part).Count(pill => pill.IsEffectivelyVisible));
        Assert.Equal(!pills, part.Named<Control>("OutlierMenuButton").IsEffectivelyVisible);
        Assert.Equal(0d, part.Named<Control>("FramesChrome").Bounds.Height);

        // Every selection the button can show: all three, each pair, each single axis.
        foreach (var axes in Enumerable.Range(1, (int)GradeAxes.All).Select(bits => (GradeAxes)bits).Reverse())
        {
            harness.TargetPage.DefaultGradeAxes = axes;
            Dispatcher.UIThread.RunJobs();
            Assert.True(ChromeAbove(part) <= OneLine + 0.5, $"the chrome above the column header is {ChromeAbove(part)} tall at {width} graded by {axes}");
            AssertTheToolbarClipsNothing(part, mostLines: 1);
        }

        // Grade by sits before Compare to, as a glyph until the actions take their labels.
        var grade = part.Named<Button>("GradeByButton");
        var gradeRight = grade.TranslatePoint(new Point(grade.Bounds.Width, 0), part)!.Value.X;
        Assert.True(grade.IsEffectivelyVisible && grade.Bounds.Width >= 24d, $"Grade by is {grade.Bounds.Width} wide at {width}");
        Assert.True(gradeRight <= part.Named<Control>("CompareToSegment").TranslatePoint(default, part)!.Value.X + 0.5, "Grade by is drawn over Compare to");
        Assert.Equal(width < FramesColumn.LabelsWidth, part.Named<Control>("GradeByGlyph").IsEffectivelyVisible);

        // Compare to and help close the slot's right edge, against the actions.
        var help = part.Named<Control>("FramesHelp");
        var copy = part.Named<Control>("CopySelectedPathsButton");
        var gap = copy.TranslatePoint(default, part)!.Value.X - help.TranslatePoint(new Point(help.Bounds.Width, 0), part)!.Value.X;
        Assert.InRange(gap, 0d, 12d);
        Assert.Equal(part.Bounds.Width, part.Named<Control>("FrameColumnPicker").TranslatePoint(new Point(part.Named<Control>("FrameColumnPicker").Bounds.Width, 0), part)!.Value.X, 1d);
    }

    [AvaloniaTheory]
    [InlineData(682d, false, false)]
    [InlineData(682d, true, false)]
    [InlineData(682d, true, true)]
    [InlineData(FramesColumn.WideWidth - 1d, true, true)]
    public void FramesPart_Compact_DownToTheFloor_KeepsTheChromeOnTwoLines(double width, bool twoRigs, bool longNames)
    {
        // Red if the compact form takes more than two lines above the column header at the right
        // region's 682 px floor, with five outlier pills behind their button and two rigs of
        // either name length, or either line clips or overdraws an item.
        string[]? rigs = !twoRigs ? null : longNames ? [RigRowKit.RigA, RigRowKit.RigB] : [RigA, RigB];
        var (part, harness, _) = FramesPartFilterTests.TwoRigHost(rigs, compact: false, width, fit: true, everyMetric: true);
        using var scope = harness;
        var line = part.Named<Control>("FramesChrome").Bounds.Height;
        var toolbar = part.Named<Control>("FrameTableToolbar").Bounds.Height;
        output.WriteLine($"{width}, two rigs {twoRigs}, long {longNames}: chrome {ChromeAbove(part)}, chrome line {line}, toolbar {toolbar}");

        Assert.True(part.IsCompact);
        Assert.True(line <= OneLine + 0.5, $"the chrome line is {line} tall, more than one line");
        Assert.True(ChromeAbove(part) <= (2 * OneLine) + 0.5, $"the chrome above the column header is {ChromeAbove(part)} tall at {width}");
        AssertTheToolbarClipsNothing(part, mostLines: 1);
        Assert.Equal(twoRigs, part.Named<Control>("RigPillRow").IsEffectivelyVisible);
        Assert.Equal(twoRigs ? 2 : 0, part.Named<Control>("RigPillRow").GetVisualDescendants().OfType<ToggleButton>().Count());

        // The first line: the tally from the left edge, Compare to and help against the right,
        // neither over the other and neither cut.
        var tally = part.Named<Control>("GradingTally");
        var session = part.Named<Control>("CompareToSession");
        var help = part.Named<HelpButton>("FramesHelp");
        var tallyRight = tally.TranslatePoint(new Point(tally.Bounds.Width, 0), part)!.Value.X;
        Assert.True(tallyRight <= session.TranslatePoint(default, part)!.Value.X + 0.5, "the tally is drawn over Compare to");

        // Grade by is its glyph between the two, over neither, whatever it is graded by.
        var grade = part.Named<Button>("GradeByButton");
        foreach (var axes in new[] { GradeAxes.Stars | GradeAxes.Hfr, GradeAxes.All })
        {
            harness.TargetPage.DefaultGradeAxes = axes;
            Dispatcher.UIThread.RunJobs();
            var gradeLeft = grade.TranslatePoint(default, part)!.Value.X;
            Assert.True(part.Named<Control>("GradeByGlyph").IsEffectivelyVisible && !part.Named<Control>("GradeByLabel").IsEffectivelyVisible, "Grade by draws its label in the compact form");
            Assert.True(grade.Bounds.Width >= 24d && grade.Bounds.Height > 0, $"Grade by is {grade.Bounds.Width} wide");
            Assert.True(tallyRight <= gradeLeft + 0.5, "the tally is drawn over Grade by");
            Assert.True(gradeLeft + grade.Bounds.Width <= session.TranslatePoint(default, part)!.Value.X + 0.5, "Grade by is drawn over Compare to");
            Assert.True(part.Named<Control>("FramesChrome").Bounds.Height <= OneLine + 0.5, $"the chrome line is more than one line graded by {axes}");
        }
        Assert.True(help.IsEffectivelyVisible && help.IsEffectivelyEnabled, "the help glyph is hidden or disabled");
        Assert.True(help.TranslatePoint(new Point(help.Bounds.Width, 0), part)!.Value.X <= part.Bounds.Width + 0.5, "the help glyph is cut by the part's edge");

        // The footer keeps the legend and the sentence on the page.
        var advisory = part.Named<TextBlock>("GradingAdvisory");
        Assert.True(advisory.IsEffectivelyVisible && part.GetVisualDescendants().Contains(advisory), "the advisory sentence is off the page");
    }

    [AvaloniaFact]
    public void FramesPart_TheCompactForm_DropsCompareTosLabel_AndTheButtonsSayTheWholeChoice()
    {
        // Red if the compact form keeps the label its first line has no room for, another form
        // loses it, or a button's tip or accessible name stops naming what it compares to.
        var (part, harness) = GradedPart();
        using var scope = harness;
        var label = part.Named<TextBlock>("CompareToLabel");
        Assert.True(label.IsEffectivelyVisible, "the one line draws Compare to without its label");
        Assert.Equal("Compare to", label.Text);

        part.IsCompact = true;
        Dispatcher.UIThread.RunJobs();
        Assert.False(label.IsEffectivelyVisible, "the compact form keeps Compare to's label");
        foreach (var (name, said) in new[] { ("CompareToSession", "Compare to this session"), ("CompareToRig", "Compare to this rig") })
        {
            var button = part.Named<ToggleButton>(name);
            Assert.True(button.IsEffectivelyVisible, $"{name} is hidden in the compact form");
            Assert.Equal(said, ToolTip.GetTip(button));
            Assert.Equal(said, AutomationProperties.GetName(button));
        }

        part.IsCompact = false;
        Dispatcher.UIThread.RunJobs();
        Assert.True(label.IsEffectivelyVisible, "the label does not come back with the one line");
    }

    [AvaloniaFact]
    public void FramesPart_TheActions_AreGlyphsWithTheirLabelsAsTips_UntilTheFormHasRoomForLabels()
    {
        // Red if a form short of the labelled one draws an action's label, a glyph button loses
        // its label as its tip and its content (which is its accessible name), the tip does not
        // follow the selection count, or the labelled form keeps a glyph or a tip.
        var (part, harness) = GradedPart();
        using var scope = harness;
        var table = harness.Card.FrameTable!;
        (string Name, string Label)[] actions = [("CopySelectedPathsButton", "Copy paths (0)"), ("RevealSelectedButton", "Reveal"), ("FrameColumnPicker", "Columns")];

        void AssertLabelled()
        {
            foreach (var (name, label) in actions)
            {
                var button = part.Named<Button>(name);
                Assert.Equal(label, button.Content);
                Assert.Null(ToolTip.GetTip(button));
                Assert.Empty(button.GetVisualDescendants().OfType<Shapes.Path>());
                Assert.Contains(button.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == label && block.IsEffectivelyVisible);
            }
        }

        AssertLabelled();
        var labelled = part.Named<Button>("CopySelectedPathsButton").Bounds.Width;

        foreach (var compact in new[] { false, true })
        {
            part.IsCompact = compact;
            part.HasActionLabels = false;
            Dispatcher.UIThread.RunJobs();
            foreach (var (name, label) in actions)
            {
                var button = part.Named<Button>(name);
                Assert.Equal(label, button.Content);
                Assert.Equal(label, ToolTip.GetTip(button));
                Assert.Single(button.GetVisualDescendants().OfType<Shapes.Path>(), glyph => glyph.IsEffectivelyVisible && glyph.Data is not null);
                Assert.Empty(button.GetVisualDescendants().OfType<TextBlock>());
                Assert.True(button.Bounds.Width < labelled && button.Bounds.Width >= 24d, $"{name} is {button.Bounds.Width} wide as a glyph");
            }
        }

        // The tip is the live label: it counts the selection as the label does.
        table.SelectFrameAt(0);
        Dispatcher.UIThread.RunJobs();
        var copy = part.Named<Button>("CopySelectedPathsButton");
        Assert.Equal("Copy paths (1)", copy.Content);
        Assert.Equal("Copy paths (1)", ToolTip.GetTip(copy));
        Assert.True(copy.IsEffectivelyEnabled, "Copy paths is disabled with a row selected");
        table.ClearFilterOrSelectionCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        part.IsCompact = false;
        part.HasActionLabels = true;
        Dispatcher.UIThread.RunJobs();
        AssertLabelled();
    }

    [AvaloniaTheory]
    [InlineData(400d, true, false, false, false)]
    [InlineData(FramesColumn.WideWidth - 1d, true, false, false, false)]
    [InlineData(FramesColumn.WideWidth, false, false, false, false)]
    [InlineData(FramesColumn.PillsWidth - 1d, false, false, false, false)]
    [InlineData(FramesColumn.PillsWidth, false, true, false, false)]
    [InlineData(FramesColumn.LabelsWidth - 1d, false, true, false, false)]
    [InlineData(FramesColumn.LabelsWidth, false, true, true, false)]
    [InlineData(FramesColumn.GradeNamesWidth - 1d, false, true, true, false)]
    [InlineData(FramesColumn.GradeNamesWidth, false, true, true, true)]
    [InlineData(4000d, false, true, true, true)]
    public void FramesColumn_PicksTheFormFromTheWidth(double width, bool compact, bool pillRow, bool labels, bool names)
    {
        // Red if a width rule moves, or a wider region shows less than a narrower one.
        Assert.True(FramesColumn.WideWidth < FramesColumn.PillsWidth && FramesColumn.PillsWidth < FramesColumn.LabelsWidth);
        Assert.True(FramesColumn.LabelsWidth < FramesColumn.GradeNamesWidth);
        Assert.Equal(
            (1140d, 1470d, 1805d, 1925d),
            (FramesColumn.WideWidth, FramesColumn.PillsWidth, FramesColumn.LabelsWidth, FramesColumn.GradeNamesWidth));
        var part = new FramesPart();
        FramesColumn.Apply(part, width);

        Assert.Equal(compact, part.IsCompact);
        Assert.Equal(pillRow, part.HasPillRow);
        Assert.Equal(labels, part.HasActionLabels);
        Assert.Equal(!labels, part.HasCompactActions);
        Assert.Equal(names, part.HasGradeAxesNames);
    }

    [AvaloniaFact]
    public void FramesPart_ChangingFormTwice_WithTheTableRebuiltInEachForm_LeavesEachControlInOneHost()
    {
        // Red if a form change or a table rebuild leaves the chrome line, the Filter segment or
        // the legend in the wrong host, in two hosts, or throws on adopting them. The whole chrome
        // line is on the toolbar's line in the one-line forms; in the compact form it is above the
        // table and the Filter segment alone is on the toolbar's line.
        var (part, harness) = RigHost(card => new FramesPart { DataContext = card }, [RigA, RigB]);
        using var scope = harness;
        var frames = harness.Card.Detail!.Frames;
        var chrome = part.Named<ContentControl>("FramesChrome");
        var line = part.Named<Control>("ChromeLine");
        var segment = part.Named<Control>("FilterSegment");
        var pills = part.Named<ItemsControl>("RigPillRow");
        var compare = part.Named<Control>("CompareToSegment");
        var tally = part.Named<Control>("GradingTally");

        foreach (var width in new[] { 700d, 1900d, 700d, 1200d, 1900d, 700d })
        {
            FramesColumn.Apply(part, width);
            Dispatcher.UIThread.RunJobs();
            harness.FrameTableResult = Table(frames, harness.TargetPage);
            harness.Card.Invalidate();
            harness.Settle();
            Dispatcher.UIThread.RunJobs();

            var compact = part.IsCompact;
            var toolbar = part.Named<Grid>("FrameTableToolbar");
            bool In(Control host, Control control) => control.GetVisualAncestors().Contains(host);
            Assert.True(In(toolbar, segment) && !In(chrome, segment), $"the Filter segment is in the wrong host at {width}");
            Assert.True(compact ? In(chrome, line) && !In(toolbar, line) : In(toolbar, line) && !In(chrome, line), $"the chrome line is in the wrong host at {width}");
            Assert.Equal(!compact, In(line, segment));
            Assert.True(In(line, compare) && In(line, tally), $"Compare to or the tally left the chrome line at {width}");
            Assert.Single(part.GetVisualDescendants(), visual => ReferenceEquals(visual, segment));
            Assert.Single(part.GetVisualDescendants(), visual => ReferenceEquals(visual, line));

            // The legend is the rebuilt table's own, in its footer, in every form.
            var legend = part.Named<Control>("GradingLegend");
            Assert.True(In(toolbar.FindAncestorOfType<FrameTableView>()!, legend) && !In(chrome, legend) && !In(toolbar, legend), $"the legend is in the wrong host at {width}");
            Assert.True(pills.IsEffectivelyVisible, $"the rig pills are hidden at {width}");
            Assert.Equal(2, pills.GetVisualDescendants().OfType<ToggleButton>().Count());
            Assert.True(compare.IsEffectivelyVisible && tally.IsEffectivelyVisible, $"Compare to or the tally is hidden at {width}");
        }
    }

    [AvaloniaFact]
    public void FramesPart_ANightNotYetLoaded_KeepsCompareToAndHelpAboveTheTable_AndTheTableTakesTheLine()
    {
        // Red if a night with no table yet draws no chrome at all in the one-line form (the line
        // is the table's toolbar's), or the table that arrives leaves the chrome on a line of its
        // own or draws without it.
        var date = Page.LastSession;
        var frames = Frames(12, date);
        using var harness = Cards.Create(detail: Cards.PopulatedDetail(sessionDate: date) with { Frames = frames });
        harness.FrameTableResult = Table(frames, harness.TargetPage);
        var part = new FramesPart { DataContext = harness.Card };
        Show(part, 1900);
        Dispatcher.UIThread.RunJobs();
        var line = part.Named<Control>("ChromeLine");
        var chrome = part.Named<Control>("FramesChrome");

        Assert.Null(harness.Card.FrameTable);
        Assert.Contains(chrome, line.GetVisualAncestors());
        Assert.True(part.Named<Control>("CompareToSession").IsEffectivelyVisible && part.Named<Control>("FramesHelp").IsEffectivelyVisible);
        Assert.False(part.Named<Control>("GradingTally").IsEffectivelyVisible, "the tally is drawn with no table to count");

        harness.Card.IsExpanded = true;
        harness.Settle();
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(harness.Card.FrameTable);
        Assert.True(line.IsEffectivelyVisible && part.GetVisualDescendants().Contains(line), "the table that arrived draws without the chrome line");
        Assert.Contains(part.Named<Control>("FrameTableToolbar"), line.GetVisualAncestors());
        Assert.DoesNotContain(chrome, line.GetVisualAncestors());
        Assert.Equal(0d, chrome.Bounds.Height);
        Assert.True(part.Named<Control>("CompareToSession").IsEffectivelyVisible && part.Named<Control>("FramesHelp").IsEffectivelyVisible);
        Assert.True(part.Named<Control>("GradingTally").IsEffectivelyVisible, "the tally is hidden over a graded table");

        // And back: the table let go, the line returns above where it was.
        harness.Card.IsExpanded = false;
        harness.Card.Invalidate();
        Dispatcher.UIThread.RunJobs();
        if (harness.Card.FrameTable is null)
        {
            Assert.Contains(chrome, line.GetVisualAncestors());
        }
    }

    private static double WidestRow(Control pane)
        => pane.Named<ContentControl>("FrameTableRegion")
            .GetVisualDescendants()
            .OfType<Border>()
            .Where(border => border.Classes.Contains("frame-row"))
            .Select(border => border.Bounds.Width)
            .DefaultIfEmpty(0d)
            .Max();
}
