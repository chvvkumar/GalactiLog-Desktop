using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GalactiLog.App.Tests.TestSupport;
using GalactiLog.App.ViewModels.TargetDetail;
using GalactiLog.App.Views.TargetDetail;
using GalactiLog.App.Views.TargetDetail.Parts;
using GalactiLog.Core.Integrations;
using GalactiLog.Core.Settings;
using GalactiLog.Core.Survey;
using Xunit;
using static GalactiLog.App.Tests.TestSupport.TargetPartHost;
using Factory = GalactiLog.App.Tests.TestSupport.TargetDetailViewModelTestFactory;

namespace GalactiLog.App.Tests.Views.TargetDetail.Parts;

// Content cases for the identity line, the log line, the callouts and the overflow and survey actions, hosted on the part alone.
public class TargetHeaderPartTests
{
    [AvaloniaFact]
    public void TheHeader_HasNoLayoutBox()
    {
        // A failure looks like the stage 3 layout selector still drawn beside Details.
        using var harness = Factory.Create().Settle();
        var view = new TargetHeaderPart { DataContext = harness.ViewModel };
        Show(view);

        Assert.True(view.Named<Button>("DetailsButton").IsEffectivelyVisible, "the header did not render");
        Assert.Null(view.NamedOrNull<ComboBox>("LayoutSelector"));
        Assert.Empty(view.GetVisualDescendants().OfType<ComboBox>());
    }

    // The outcome line beneath the header, which is the whole of what the action reports.
    [AvaloniaFact]
    public async Task TargetDetailView_RendersTheReResolveStatusLine()
    {
        using var harness = Factory.Create().Settle();
        harness.ReResolveOutcome = (false, "M 31 resolved from Offline. Nothing changed.");
        var view = new TargetHeaderPart { DataContext = harness.ViewModel };
        Show(view);

        var status = view.Named<TextBlock>("ReResolveStatus");
        Assert.False(status.IsVisible);

        await harness.ViewModel.ReResolveCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(status.IsVisible);
        Assert.Equal("M 31 resolved from Offline. Nothing changed.", status.Text);
    }

    [AvaloniaFact]
    public void TargetDetailView_MergedAwayCallout_NamesTheWinner()
    {
        var winnerId = Guid.Parse("40000000-0000-0000-0000-000000000000");
        using var harness = Factory.Create(get: _ => null, mergedInto: (winnerId, "M 31", "NGC 224")).Settle();
        var view = new TargetHeaderPart { DataContext = harness.ViewModel };
        Show(view);

        // Ruling Q12: the merge is named rather than hidden, and the generic stale-key callout
        // gives way to the one that says what happened.
        Assert.True(view.Named<ContentControl>("MergedAwayCallout").IsVisible);
        Assert.False(view.Named<ContentControl>("MissingCallout").IsVisible);

        Assert.Contains("This target was merged into \"M 31\".", VisibleTexts(view));

        var open = view.Named<Button>("OpenMergedIntoButton");
        Assert.True(open.IsEffectivelyEnabled);
        Assert.Equal("Open M 31", open.Content);
    }

    [AvaloniaFact]
    public void TargetDetailView_PrunedGroup_KeepsThePlainStaleKeyCallout()
    {
        using var harness = Factory.Create(get: _ => null).Settle();
        var view = new TargetHeaderPart { DataContext = harness.ViewModel };
        Show(view);

        Assert.True(view.Named<ContentControl>("MissingCallout").IsVisible);
        Assert.False(view.Named<ContentControl>("MergedAwayCallout").IsVisible);
    }

    [AvaloniaFact]
    public void TargetDetailView_TheThreeRareActions_AreInTheOverflowFlyout()
    {
        // P12 R10 and the workflow panel: rename, merge and re-resolve are rare, so they are one
        // click deeper and the identity line stays short. Their names are unchanged.
        using var harness = Factory.Create().Settle();
        var view = new TargetHeaderPart { DataContext = harness.ViewModel };
        Show(view);

        // The three names survive the move, which is what lets the existing cases re-target with
        // no logic change; the elements behind them are menu items now, not buttons.
        Assert.NotNull(view.Named<MenuItem>("RenameButton"));
        Assert.NotNull(view.Named<MenuItem>("MergeButton"));
        Assert.NotNull(view.Named<MenuItem>("ReResolveButton"));

        Assert.Equal("Rename", MenuItemFromOverflow(view, "RenameButton").Header);
        Assert.Equal("Merge into another target", MenuItemFromOverflow(view, "MergeButton").Header);
        Assert.Equal("Re-resolve", MenuItemFromOverflow(view, "ReResolveButton").Header);
    }

    // Phase 18 Task 6, spec 12.4: the fourth standing entry, after Re-resolve, disabled with the
    // Export flyout's sentence until a night is checked.
    [AvaloniaFact]
    public void TheOverflow_CarriesCreateMosaic_AfterReResolve_DisabledUntilANightIsChecked()
    {
        using var harness = Factory.Create().Settle();
        var view = new TargetHeaderPart { DataContext = harness.ViewModel };
        Show(view);

        var item = MenuItemFromOverflow(view, "CreateMosaicMenuItem");
        Assert.Equal("Create mosaic from selected nights", item.Header);
        Assert.True(item.IsVisible);
        Assert.False(item.IsEffectivelyEnabled);
        Assert.Equal("Select one or more nights first", ToolTip.GetTip(item));
        var menu = Assert.IsAssignableFrom<MenuFlyout>(view.Named<Button>("OverflowButton").Flyout);
        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(items.IndexOf(MenuItemFromOverflow(view, "ReResolveButton")) + 1, items.IndexOf(item));

        harness.ViewModel.Sessions[0].IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.True(item.IsEffectivelyEnabled);
        Assert.Null(ToolTip.GetTip(item));
    }

    [AvaloniaFact]
    public void TargetDetailView_LogLine_CarriesBothSpecDisclosures()
    {
        // Spec 12.4 asks for the count of frames excluded for lack of a plate scale and for the
        // eccentricity pool's source and excluded count. Both survive as one tertiary sentence,
        // which the facts line's disclosure button carries on its tooltip and in its flyout.
        using var harness = Factory.Create().Settle();
        var view = new TargetHeaderPart { DataContext = harness.ViewModel };
        Show(view);

        var button = view.Named<Button>("DisclosureButton");
        Assert.True(button.IsEffectivelyVisible);
        var tip = Assert.IsType<string>(ToolTip.GetTip(button));
        Assert.Contains("23 frames without a plate scale", tip);
        Assert.Contains("measured by header", tip);

        Assert.NotNull(button.Flyout);
        button.Flyout!.ShowAt(button);
        Dispatcher.UIThread.RunJobs();

        var disclosure = view.Named<TextBlock>("LogLineDisclosure");
        Assert.True(disclosure.IsEffectivelyVisible, "the flyout did not draw the disclosure sentence");
        Assert.Equal(tip, disclosure.Text);
        Assert.Equal(TextWrapping.Wrap, disclosure.TextWrapping);
        button.Flyout.Hide();

        // The four facts, each a figure beside its word, and the equipment after them.
        Assert.Equal(["12.4 h", "integration"], FactTexts(view, "IntegrationFact"));
        Assert.Equal(["2", "nights"], FactTexts(view, "NightsFact"));
        Assert.Equal(["148", "light frames"], FactTexts(view, "FramesFact"));
        var span = view.Named<StackPanel>("DateSpanFact");
        Assert.Equal([harness.ViewModel.Totals!.DateSpanTileText], FactTexts(view, "DateSpanFact"));
        Assert.Contains(" to ", harness.ViewModel.Totals.DateSpanTileText);
        Assert.Equal("Date span", ToolTip.GetTip(span));
        Assert.Contains("on ASI2600MM, RC8.", VisibleTexts(view));
    }

    // A failure is a page with nothing to disclose still drawing the button, which would open an
    // empty flyout.
    [AvaloniaFact]
    public void TheDisclosureButton_IsAbsent_WithNothingToDisclose()
    {
        using var harness = With(Factory.PopulatedTotals(hfrArcsecExcluded: 0, eccentricityExcluded: 0, eccentricitySource: null));
        Assert.False(
            harness.ViewModel.Totals!.HasLogLineDisclosure,
            "the fixture still discloses something, so this case cannot fail");
        var view = new TargetHeaderPart { DataContext = harness.ViewModel };
        Show(view);

        Assert.False(view.Named<Button>("DisclosureButton").IsVisible);
    }

    // A failure is "1 nights" or "1 light frames" on a target shot once.
    [AvaloniaFact]
    public void TheFactsLine_AgreesItsWordsWithACountOfOne()
    {
        using var harness = With(Factory.PopulatedTotals() with { SessionCount = 1, FrameCount = 1 });
        var view = new TargetHeaderPart { DataContext = harness.ViewModel };
        Show(view);

        Assert.Equal(["1", "night"], FactTexts(view, "NightsFact"));
        Assert.Equal(["1", "light frame"], FactTexts(view, "FramesFact"));
    }

    // The figure is what the eye looks for, so it takes the primary ink and its word the
    // secondary; a failure is a figure tinted with a metric colour or a word as loud as its figure.
    [AvaloniaFact]
    public void TheFactsLine_DrawsFiguresInThePrimaryInk_AndTheirWordsInTheSecondary()
    {
        using var harness = Factory.Create().Settle();
        var view = new TargetHeaderPart { DataContext = harness.ViewModel };
        Show(view);

        var primary = TokenColor(view, "ColorTextPrimary");
        var secondary = TokenColor(view, "ColorTextSecondary");
        Assert.NotEqual(primary, secondary);
        foreach (var name in new[] { "IntegrationFact", "NightsFact", "FramesFact" })
        {
            var blocks = view.Named<StackPanel>(name).Children.OfType<TextBlock>().ToList();
            Assert.Equal(2, blocks.Count);
            Assert.Equal(primary, Assert.IsAssignableFrom<ISolidColorBrush>(blocks[0].Foreground).Color);
            Assert.Equal(secondary, Assert.IsAssignableFrom<ISolidColorBrush>(blocks[1].Foreground).Color);
            Assert.Equal(blocks[0].FontSize, blocks[1].FontSize);
        }

        var date = view.Named<StackPanel>("DateSpanFact").Children.OfType<TextBlock>().Single();
        Assert.Equal(primary, Assert.IsAssignableFrom<ISolidColorBrush>(date.Foreground).Color);
    }

    // The header is the title line and one facts line: every pixel more is taken from the frame
    // table below it. A failure is the totals back in cards, the facts on more than one line at a
    // width that fits them, or the absent status lines still charging a gap.
    [AvaloniaFact]
    public void TheHeader_AtAWideWidth_IsTheTitleLineAndOneFactsLine()
    {
        using var harness = With(Factory.PopulatedTotals() with
        {
            FiltersUsed = ["L", "R", "G", "B"],
            IntegrationSecondsByFilter = new Dictionary<string, double>
            {
                ["L"] = 7_200d,
                ["R"] = 3_600d,
                ["G"] = 3_600d,
                ["B"] = 3_600d,
            },
        });
        var view = new TargetHeaderPart { DataContext = harness.ViewModel, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        Show(view, width: 1400, height: 900);

        var line = view.Named<WrapPanel>("LogLine");
        var children = line.Children.Where(child => child.IsEffectivelyVisible).ToList();
        Assert.Equal(7, children.Count);

        // One line: the panel is as tall as its tallest child, which is a filter chip, and no
        // taller.
        var tallest = children.Max(child => child.Bounds.Height);
        Assert.Equal(view.Named<ItemsControl>("FilterChips").Bounds.Height, tallest);
        Assert.Equal(tallest, line.Bounds.Height);
        Assert.Equal(0d, view.Named<StackPanel>("StatusLines").Bounds.Height);
        Assert.DoesNotContain(view.GetVisualDescendants().OfType<Border>(), border => border.Classes.Contains("panel"));

        // The whole header: the title line at its buttons' height, the 4 pixel step, the facts
        // line. The harness's stub face is shorter than the shipped one, so the sum is asserted
        // rather than a pixel figure; the ceiling is the 64 pixels the header may take.
        var titleLine = view.Named<Button>("DetailsButton").Bounds.Height;
        Assert.Equal(titleLine + 4d + tallest, view.Bounds.Height);
        Assert.True(view.Bounds.Height <= 64d, $"the header is {view.Bounds.Height} px tall");
    }

    // A failure is a fact trimmed or drawn past the edge on a narrow window rather than moved to
    // the next line whole.
    [AvaloniaFact]
    public void TheFactsLine_OnANarrowWindow_WrapsWholeFactsInsideTheHeader()
    {
        using var harness = With(Factory.PopulatedTotals() with
        {
            FiltersUsed = ["L", "R", "G", "B", "Ha", "OIII", "SII"],
            IntegrationSecondsByFilter = new Dictionary<string, double>
            {
                ["L"] = 7_200d,
                ["R"] = 3_600d,
                ["G"] = 3_600d,
                ["B"] = 3_600d,
                ["Ha"] = 3_600d,
                ["OIII"] = 3_600d,
                ["SII"] = 3_600d,
            },
        });
        var view = new TargetHeaderPart { DataContext = harness.ViewModel, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        Show(view, width: 420, height: 600);

        var line = view.Named<WrapPanel>("LogLine");
        var children = line.Children.Where(child => child.IsEffectivelyVisible).ToList();
        Assert.True(
            children.Select(child => child.Bounds.Y).Distinct().Count() > 1,
            "the facts line did not wrap, so this case cannot fail");
        Assert.All(children, child =>
        {
            Assert.True(child.Bounds.Width > 0d);
            Assert.True(
                child.Bounds.Right <= line.Bounds.Width + 0.5d,
                $"{child.Name} ends at {child.Bounds.Right} in a line {line.Bounds.Width} wide");
        });

        // Every chip is drawn whole inside the chips' own extent.
        var chips = view.Named<ItemsControl>("FilterChips");
        var drawn = chips.GetVisualDescendants().OfType<GalactiLog.App.Controls.FilterChip>().ToList();
        Assert.Equal(7, drawn.Count);
        Assert.All(drawn, chip => Assert.True(chip.Bounds.Right <= chips.Bounds.Width + 0.5d));
    }

    private static List<string> FactTexts(Control view, string name)
        => [.. view.Named<StackPanel>(name).Children.OfType<TextBlock>().Select(block => block.Text ?? "")];

    [AvaloniaFact]
    public void AstroBinCsvResultLine_IsHidden_UntilTheViewModelSetsIt()
    {
        using var page = BuildPage();
        var view = new TargetHeaderPart { DataContext = page };
        Show(view);

        var line = view.Named<TextBlock>("AstroBinCsvResultLine");
        Assert.False(line.IsVisible);
    }

    // Avalonia shows no tooltip on a disabled control unless ShowOnDisabled is set.
    [AvaloniaFact]
    public void SurveyViewButton_CoordinatesSwitchOff_IsVisibleDisabledAndShowsItsTooltip()
    {
        using var harness = Factory
            .Create(
                general: new GeneralSettings { SurveyDownloadsEnabled = false },
                openSurveyView: _ => Task.CompletedTask)
            .Settle();
        var view = new TargetHeaderPart { DataContext = harness.ViewModel };
        Show(view);

        var button = view.Named<Button>("SurveyViewButton");

        Assert.True(button.IsVisible);
        Assert.False(button.IsEffectivelyEnabled);
        Assert.Equal(SurveyMessages.DisabledTooltip, ToolTip.GetTip(button));
        Assert.True(ToolTip.GetShowOnDisabled(button));

        // The delegate is present throughout, so a failure past this point is the switch, not the
        // delegate, failing to gate the button.
        harness.General = harness.General with { SurveyDownloadsEnabled = true };
        harness.RaiseGeneralChanged();
        harness.Settle();
        Dispatcher.UIThread.RunJobs();

        Assert.True(button.IsEffectivelyEnabled);
    }

    // A failure is the filters out of the bars' order, the wrong hours text, or chips drawn with no
    // filter used.
    [AvaloniaFact]
    public void FilterChips_ShowThePerFilterHoursInTheBarsOrder_AndHideWithNoBars()
    {
        using var harness = With(Factory.PopulatedTotals() with
        {
            FiltersUsed = ["Ha", "OIII", "SII"],
            IntegrationSecondsByFilter = new Dictionary<string, double>
            {
                ["Ha"] = 7_200d,
                ["OIII"] = 3_600d,
                ["SII"] = 1_800d,
            },
        });
        var view = new TargetHeaderPart { DataContext = harness.ViewModel };
        Show(view);

        var chips = view.Named<ItemsControl>("FilterChips");
        Assert.True(chips.IsEffectivelyVisible);
        var labels = chips.GetVisualDescendants().OfType<StackPanel>()
            .Select(chip => string.Join(" ", chip.Children.OfType<TextBlock>().Select(text => text.Text)))
            .ToList();
        Assert.Equal(["SII 0.5 h", "Ha 2.0 h", "OIII 1.0 h"], labels);

        // The shared filter chip: the tint's 18 percent wash as the chip's own fill, so the label
        // is never faded with it.
        var washes = chips.GetVisualDescendants().OfType<GalactiLog.App.Controls.FilterChip>()
            .Select(chip => chip.Wash)
            .OfType<Avalonia.Media.ISolidColorBrush>()
            .ToList();
        Assert.Equal(3, washes.Count);
        Assert.All(washes, wash => Assert.Equal(0x2E, wash.Color.A));

        using var empty = With(Factory.PopulatedTotals() with
        {
            FiltersUsed = [],
            IntegrationSecondsByFilter = new Dictionary<string, double>(),
        });
        var bare = new TargetHeaderPart { DataContext = empty.ViewModel };
        Show(bare);

        Assert.False(bare.Named<ItemsControl>("FilterChips").IsEffectivelyVisible);
    }

    // Spec 12.4 places the button between Reveal folder and the overflow menu; a failure is the
    // button drawn elsewhere in the header.
    [AvaloniaFact]
    public void ActionRow_ChildOrder_IsRevealFolderThenSurveyViewThenOverflow()
    {
        using var harness = Factory.Create().Settle();
        var view = new TargetHeaderPart { DataContext = harness.ViewModel };
        Show(view);

        var revealFolder = view.Named<Button>("RevealFolderButton");
        var row = Assert.IsType<StackPanel>(revealFolder.Parent);
        var firstThree = row.Children.OfType<Button>().Take(3).Select(button => button.Name ?? "").ToArray();

        // The Details toggle follows the overflow menu and is not pinned here.
        Assert.Equal(["RevealFolderButton", "SurveyViewButton", "OverflowButton"], firstThree);
    }

    [AvaloniaFact]
    public void TargetHeaderPart_AtThePagesAllotment_TheOtherNamesAndTheActionsDoNotOverlap()
    {
        // Phase 12 verification, deviation 2. The names were a horizontal StackPanel inside the
        // identity line's star column, and a horizontal StackPanel measures its children at
        // infinite width, so at 1280x800 Copy frame list was drawn on top of the "NGC 224, M 31"
        // other-names text. Both were painted, one over the other.
        //
        // The third alias is what makes this case able to fail. The shipped window runs at an 18 px
        // root (general.text_size "large") and the harness's stub face is narrower than that per
        // character, so the aliases the fixture carries stop short of the first action here while
        // they overprint it in the application. The names the page has to fit are what changes
        // between the two; the layout rule being asserted is the same one.
        //
        // Phase 16 (Task 5b review P2): the first action is the Export button, which is narrower
        // than the Copy frame list button it replaced, so the actions block asks for less width and
        // the names have more. Re-measured in this harness after the change: the names end 14 px
        // short of the button, where they ended 4 px short of Copy frame list before it. The case
        // still sits near its edge, and the rule asserted is unchanged. The shipped 1280x800 window
        // at the 18 px root has not been re-measured since the button narrowed; that is the
        // launched-app question already on the coordinator's desk (spec line 4671).
        //
        // Polish wave 9 ruling 1: Export moved into the Nights ledger, so the header's first action
        // is Reveal folder.
        using var harness = Factory
            .Create(get: _ => Factory.PopulatedDetail(
                header: Factory.PopulatedHeader() with
                {
                    Aliases = ["NGC 224", "Andromeda Galaxy", "UGC 454"],
                }))
            .Settle();
        var view = new TargetHeaderPart { DataContext = harness.ViewModel, Margin = new Thickness(20, 0) };
        ShowAtThePagesAllotment(view);

        var others = view.Named<TextBlock>("OtherNames");
        var firstAction = view.Named<Button>("RevealFolderButton");
        Assert.True(others.IsEffectivelyVisible, "the fixture drew no other names, so this case cannot fail");
        Assert.True(firstAction.IsEffectivelyVisible);

        Rect InPage(Control control)
        {
            var origin = control.TranslatePoint(new Point(0, 0), view);
            Assert.NotNull(origin);
            return new Rect(origin!.Value, control.Bounds.Size);
        }

        var names = InPage(others);
        var action = InPage(firstAction);
        Assert.True(names.Width > 0d && action.Width > 0d);
        Assert.False(
            names.Intersects(action),
            $"the other names at {names} and Reveal folder at {action} overlap");
    }
}
