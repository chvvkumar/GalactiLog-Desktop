using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GalactiLog.App.Controls;
using GalactiLog.App.Services;
using GalactiLog.App.Tests.TestSupport;
using GalactiLog.App.Tests.ViewModels;
using GalactiLog.App.ViewModels.TargetDetail;
using GalactiLog.App.Views.TargetDetail.Layouts;
using GalactiLog.App.Views.TargetDetail.Parts;
using GalactiLog.Core.Metrics;
using GalactiLog.Core.Settings;
using GalactiLog.Data.Queries;
using Xunit;
using static GalactiLog.App.Tests.Views.TargetDetail.Parts.NightPartsTestKit;
using Cards = GalactiLog.App.Tests.TestSupport.SessionCardViewModelTestFactory;
using Page = GalactiLog.App.Tests.TestSupport.TargetDetailViewModelTestFactory;

namespace GalactiLog.App.Tests.Views.TargetDetail.Parts;

// The frames toolbar's Grade by button and its flyout, through the controls: real presses on the
// button and on the boxes, with a frame table that grades by the night's axes the way the
// application's does.
public class FramesPartGradeByTests
{
    /// <summary>Six frames whose axes disagree: star count on the baseline, HFR and eccentricity
    /// three deviations out. A reject over all three axes and by either of those two, a watch by
    /// star count with one of them, good by star count alone.</summary>
    private static IReadOnlyList<FrameRow> SplitFrames(DateOnly date)
    {
        var fine = new MetricGrade(0d, 900d);
        var bad = new MetricGrade(3d, 2.1d);
        var grading = new FrameGrading(bad, bad, bad, bad, fine, fine, fine, fine, fine);
        return [.. Enumerable.Range(0, 6).Select(i => FrameTableViewModelTests.Frame(
            fileName: $"frame_{i:000}.fits",
            captureDate: date.ToDateTime(new TimeOnly(21, 0)).AddMinutes(i),
            filterUsed: "Ha",
            exposureTime: 300d,
            medianHfr: 2.8d,
            eccentricity: 0.55d,
            detectedStars: 900) with
        { Grading = grading })];
    }

    private static (FramesPart Part, Cards.Harness Harness, FrameTableViewModel Table) Host(
        double width = 2000,
        TargetPageSettings? stored = null,
        string? groupKey = null,
        GradeAxes? storedForNight = null,
        bool expand = true)
    {
        var date = Page.LastSession;
        var frames = SplitFrames(date);
        var detail = Cards.PopulatedDetail(sessionDate: date, insights: []) with
        {
            GroupKey = groupKey ?? Page.ResolvedGroupKey,
            Frames = frames,
            GradeAxesByNight = storedForNight is { } axes
                ? new Dictionary<DateOnly, GradeAxes> { [date] = axes }
                : SessionDetail.NoGradeAxes,
        };
        var holder = new TargetPageState(stored);
        var harness = Cards.Create(detail: detail, groupKey: groupKey, targetPage: holder);

        // The table as the host's factory builds it: scored by each frame's own night.
        var display = new DisplaySettings();
        var table = new FrameTableViewModel(
            frames,
            display,
            new DisplayColumnWriter(() => display, _ => { }),
            new ShellIntegration(copyText: null, start: _ => null),
            openPreview: null,
            new GeneralSettings { Timezone = "UTC", Use24HTime = true },
            getHeaders: _ => null,
            targetPage: holder,
            groupKey: detail.GroupKey,
            nights: detail.FrameNights(),
            storedGradeAxes: detail.GradeAxesByNight);
        harness.FrameTableResult = table;
        if (expand)
        {
            harness.Card.IsExpanded = true;
            harness.Settle();
        }

        var part = new FramesPart { DataContext = harness.Card };
        FramesColumn.Apply(part, width);
        Show(part, width);
        Dispatcher.UIThread.RunJobs();
        return (part, harness, table);
    }

    private static void Click(FramesPart part, Control target)
        => TargetPartHost.Click(Assert.IsAssignableFrom<Window>(TopLevel.GetTopLevel(part)), target);

    private static Button Button(FramesPart part) => part.Named<Button>("GradeByButton");

    private static (CheckBox Stars, CheckBox Hfr, CheckBox Eccentricity) OpenBoxes(FramesPart part)
    {
        if (Button(part).Flyout is not { IsOpen: true })
        {
            Click(part, Button(part));
        }

        Assert.True(Button(part).Flyout!.IsOpen, "a press on Grade by did not open its flyout");
        return (
            part.Named<CheckBox>("GradeByStarsBox"),
            part.Named<CheckBox>("GradeByHfrBox"),
            part.Named<CheckBox>("GradeByEccentricityBox"));
    }

    private static string ShownLabel(FramesPart part)
        => string.Join('|', Button(part).GetVisualDescendants().OfType<TextBlock>()
            .Where(block => block.IsEffectivelyVisible).Select(block => block.Text));

    [AvaloniaFact]
    public void TheFlyout_ListsTheThreeAxes_AllCheckedOnAFreshNight_WithUseDefaultOff()
    {
        // Red if the flyout misses an axis, opens with a box that does not read the selection,
        // offers Use default on a night that has nothing to clear, or drops the caption.
        var (part, harness, _) = Host();
        using var scope = harness;

        var (stars, hfr, eccentricity) = OpenBoxes(part);

        Assert.Equal(["Star count", "HFR", "Eccentricity"], new[] { stars, hfr, eccentricity }.Select(box => box.Content as string));
        Assert.All(new[] { stars, hfr, eccentricity }, box =>
        {
            Assert.True(box.IsChecked);
            Assert.True(box.IsEffectivelyVisible && box.IsEffectivelyEnabled, $"{box.Name} is hidden or disabled");
        });
        Assert.False(part.Named<Button>("GradeByUseDefault").IsEffectivelyEnabled, "Use default is enabled with no selection to clear");
        Assert.Equal("Use default", part.Named<Button>("GradeByUseDefault").Content);
        var caption = part.Named<TextBlock>("GradeByCaption");
        Assert.True(caption.IsEffectivelyVisible);
        Assert.Equal("Applies to this night only. The default is in Settings, Display.", caption.Text);
    }

    [AvaloniaFact]
    public void PressingABox_RegradesTheRowsTheScoreCellsAndTheTally_AndUseDefaultPutsThemBack()
    {
        // Red if a press does not reach the night's selection, the frame table's rows, score
        // cells or tally chips keep the old axes, or Use default leaves the selection in place.
        var (part, harness, table) = Host();
        using var scope = harness;
        var good = part.Named<TextBlock>("TallyGoodCount");
        var watch = part.Named<TextBlock>("TallyWatchCount");
        var reject = part.Named<TextBlock>("TallyRejectCount");
        Assert.Equal(("0", "0", "6"), (good.Text, watch.Text, reject.Text));
        Assert.Equal("25", FirstScoreText(part));

        var (stars, hfr, eccentricity) = OpenBoxes(part);
        Click(part, hfr);

        // Star count and eccentricity: a watch.
        Assert.Equal(GradeAxes.Stars | GradeAxes.Eccentricity, harness.Card.GradeAxes);
        Assert.Equal((true, false, true), (stars.IsChecked, hfr.IsChecked, eccentricity.IsChecked));
        Assert.Equal(("0", "6", "0"), (good.Text, watch.Text, reject.Text));
        Assert.All(table.Rows, row => Assert.True(row.IsScoreWatch));
        Assert.Equal("33", FirstScoreText(part));
        Assert.True(part.Named<Button>("GradeByUseDefault").IsEffectivelyEnabled, "Use default is off over a night with its own selection");

        Click(part, eccentricity);

        // Star count alone: good, and the one box left cannot be pressed off.
        Assert.Equal(GradeAxes.Stars, harness.Card.GradeAxes);
        Assert.Equal(("6", "0", "0"), (good.Text, watch.Text, reject.Text));
        Assert.Equal("50", FirstScoreText(part));
        Assert.True(stars.IsChecked);
        Assert.False(stars.IsEffectivelyEnabled, "the last checked axis can still be pressed off");
        Assert.True(hfr.IsEffectivelyEnabled && eccentricity.IsEffectivelyEnabled);

        Click(part, stars);
        Assert.True(stars.IsChecked, "a press on the disabled last axis unchecked its box");
        Assert.Equal(GradeAxes.Stars, harness.Card.GradeAxes);
        Assert.Equal(("6", "0", "0"), (good.Text, watch.Text, reject.Text));

        // The cells keep their own ink: the HFR cell is still a reject cell on a good row.
        Assert.All(table.Rows, row => Assert.True(row.HfrCell.IsReject && row.IsScoreGood));

        Click(part, part.Named<Button>("GradeByUseDefault"));

        Assert.Equal(GradeAxes.All, harness.Card.GradeAxes);
        Assert.False(harness.Card.HasGradeAxesOverride);
        Assert.Equal((true, true, true), (stars.IsChecked, hfr.IsChecked, eccentricity.IsChecked));
        Assert.True(stars.IsEffectivelyEnabled, "the box stays disabled once the other axes are back");
        Assert.Equal(("0", "0", "6"), (good.Text, watch.Text, reject.Text));
        Assert.Equal("25", FirstScoreText(part));
        Assert.False(part.Named<Button>("GradeByUseDefault").IsEffectivelyEnabled);
    }

    private static string? FirstScoreText(FramesPart part)
        => part.GetVisualDescendants().OfType<Grid>().First(grid => grid.Name == "ScoreCell")
            .Children.OfType<TextBlock>().Single().Text;

    [AvaloniaTheory]
    [InlineData(682d, "")]
    [InlineData(1200d, "")]
    [InlineData(1500d, "")]
    [InlineData(1850d, "Grade by")]
    [InlineData(2000d, "Grade by: HFR, Ecc")]
    public void TheButton_ShowsANarrowedSelection_WithoutItsFlyout_InEveryForm(double width, string label)
    {
        // Red if a form draws both the glyph and the words or neither, the words name the axes
        // where the form has no room for them or omit them where it has, the accent form does
        // not follow the selection, or the tip and the accessible name stop saying what is in use.
        var (part, harness, _) = Host(width);
        using var scope = harness;
        var button = Button(part);
        var glyph = part.Named<Control>("GradeByGlyph");
        var labelled = width >= FramesColumn.LabelsWidth;

        // All three: the plain button.
        Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled && button.Bounds.Width >= 24d);
        Assert.Contains("sm", button.Classes);
        Assert.DoesNotContain("accent", button.Classes);
        Assert.Equal(!labelled, glyph.IsEffectivelyVisible);
        Assert.Equal(labelled ? "Grade by" : "", ShownLabel(part));
        Assert.Equal("Grade by", AutomationProperties.GetName(button));
        Assert.Equal("Frames are scored by star count, HFR and eccentricity. This is the default from Settings.", ToolTip.GetTip(button));
        Assert.Equal(ToolTip.GetTip(button), AutomationProperties.GetHelpText(button));
        var plainWidth = button.Bounds.Width;

        harness.Card.ToggleGradeAxisCommand.Execute(GradeAxes.Stars);
        Dispatcher.UIThread.RunJobs();

        // Narrowed: the accent form in every form, and the axes by name where there is room.
        Assert.Contains("accent", button.Classes);
        Assert.Equal(!labelled, glyph.IsEffectivelyVisible);
        Assert.Equal(label, ShownLabel(part));
        Assert.Equal("Frames are scored by HFR and eccentricity. This night overrides the default.", ToolTip.GetTip(button));
        Assert.Equal(ToolTip.GetTip(button), AutomationProperties.GetHelpText(button));
        Assert.Equal("Grade by", AutomationProperties.GetName(button));
        if (width < FramesColumn.GradeNamesWidth)
        {
            Assert.Equal(plainWidth, button.Bounds.Width, 0.5);
        }

        // The accent is the theme's token, on the glyph as on the words.
        Assert.True(Application.Current!.TryFindResource("ColorAccent", out var accent));
        if (!labelled)
        {
            var stroke = Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(((Avalonia.Controls.Shapes.Path)glyph).Stroke);
            Assert.Equal(((Avalonia.Media.ISolidColorBrush)accent!).Color, stroke.Color);
        }

        harness.Card.UseDefaultGradeAxesCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain("accent", button.Classes);
        Assert.Equal(labelled ? "Grade by" : "", ShownLabel(part));
    }

    [AvaloniaFact]
    public void ANightWithAStoredSelection_OpensOnIt()
    {
        // Red if the button and the boxes show the default over a night that stored its own.
        var (part, harness, table) = Host(storedForNight: GradeAxes.Stars);
        using var scope = harness;

        Assert.Equal("Grade by: Stars", ShownLabel(part));
        Assert.Contains("accent", Button(part).Classes);
        Assert.Equal(6, table.GoodCount);
        Assert.Equal("6", part.Named<TextBlock>("TallyGoodCount").Text);

        var (stars, hfr, eccentricity) = OpenBoxes(part);
        Assert.Equal((true, false, false), (stars.IsChecked, hfr.IsChecked, eccentricity.IsChecked));
        Assert.False(stars.IsEffectivelyEnabled);
        Assert.True(part.Named<Button>("GradeByUseDefault").IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public void AnUnresolvedTarget_ShowsTheDefault_AndTakesNoEdit()
    {
        // Red if an obj: group, which has no target to store a night's selection against, offers
        // boxes that take a press, or hides which axes its frames are scored by.
        var (part, harness, table) = Host(
            stored: new TargetPageSettings { GradeAxes = "stars" }, groupKey: Page.UnresolvedGroupKey);
        using var scope = harness;

        Assert.Equal("Grade by: Stars", ShownLabel(part));
        Assert.Equal(6, table.GoodCount);

        var (stars, hfr, eccentricity) = OpenBoxes(part);
        Assert.Equal((true, false, false), (stars.IsChecked, hfr.IsChecked, eccentricity.IsChecked));
        Assert.All(new[] { stars, hfr, eccentricity }, box => Assert.False(box.IsEffectivelyEnabled, $"{box.Name} takes a press"));
        Assert.False(part.Named<Button>("GradeByUseDefault").IsEffectivelyEnabled);
        Assert.Equal("An unresolved target uses the default from Settings, Display.", part.Named<TextBlock>("GradeByCaption").Text);

        Click(part, hfr);
        Assert.False(hfr.IsChecked);
        Assert.Equal(GradeAxes.Stars, harness.Card.GradeAxes);
        Assert.Equal(6, table.GoodCount);
    }

    [AvaloniaFact]
    public void ANightNotYetLoaded_OffersNoEdit_UntilItsDetailArrives()
    {
        // Red if the boxes take a press before the night's stored selection is known, or stay
        // off once it is.
        var (part, harness, _) = Host(storedForNight: GradeAxes.Hfr, expand: false);
        using var scope = harness;

        var (stars, hfr, eccentricity) = OpenBoxes(part);
        Assert.All(new[] { stars, hfr, eccentricity }, box => Assert.False(box.IsEffectivelyEnabled, $"{box.Name} takes a press"));

        harness.Card.IsExpanded = true;
        harness.Settle();
        Dispatcher.UIThread.RunJobs();

        // The chrome line moved to the table's toolbar, which closes a flyout left open over it.
        Assert.False(Button(part).Flyout!.IsOpen, "the flyout stays open over a chrome line that moved");
        (stars, hfr, eccentricity) = OpenBoxes(part);
        Assert.Equal((false, true, false), (stars.IsChecked, hfr.IsChecked, eccentricity.IsChecked));
        Assert.True(stars.IsEffectivelyEnabled && eccentricity.IsEffectivelyEnabled);
        Assert.False(hfr.IsEffectivelyEnabled);
        Assert.Equal("Grade by: HFR", ShownLabel(part));
    }

    [AvaloniaFact]
    public void ADefaultChangedInSettings_ReachesTheOpenPage_AndLeavesANightWithItsOwnAlone()
    {
        var (part, harness, table) = Host();
        using var scope = harness;

        harness.TargetPage.DefaultGradeAxes = GradeAxes.Stars;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Grade by: Stars", ShownLabel(part));
        Assert.Equal("6", part.Named<TextBlock>("TallyGoodCount").Text);
        Assert.Equal(6, table.GoodCount);

        // Given its own selection, the night stops following.
        harness.Card.ToggleGradeAxisCommand.Execute(GradeAxes.Hfr);
        harness.TargetPage.DefaultGradeAxes = GradeAxes.All;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Grade by: Stars, HFR", ShownLabel(part));
        Assert.Equal("6", part.Named<TextBlock>("TallyWatchCount").Text);
    }
}
