using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GalactiLog.App.Controls;
using GalactiLog.App.Controls.Table;
using GalactiLog.App.Tests.TestSupport;
using GalactiLog.App.Tests.ViewModels;
using GalactiLog.App.ViewModels.TargetDetail;
using GalactiLog.App.Views.TargetDetail.Parts;
using GalactiLog.Core.Settings;
using GalactiLog.Data.Queries;
using Xunit;
using static GalactiLog.App.Tests.TestSupport.TargetPartHost;
using Cards = GalactiLog.App.Tests.TestSupport.SessionCardViewModelTestFactory;
using Factory = GalactiLog.App.Tests.TestSupport.TargetDetailViewModelTestFactory;

namespace GalactiLog.App.Tests.Views.TargetDetail.Parts;

// Content cases for the Nights list, hosted on the part alone.
public class NightsLedgerPartTests
{
    // The part at its own width, as the sidebar column draws it fully open.
    private static NightsLedgerPart AtItsOwnWidth(TargetDetailViewModel page)
        => new() { DataContext = page, HorizontalAlignment = HorizontalAlignment.Left };

    private static LedgerPage WithColumns(params CustomColumnType[] types)
    {
        var columns = types
            .Select((type, index) => CustomColumnTestFactory.Define(
                "Col " + (index + 1), type, CustomColumnScope.Session, type == CustomColumnType.Dropdown ? ["High"] : [], order: index))
            .ToList();
        var harness = LedgerPage.Create(
            columns: columns,
            ledgerKeys: [.. columns.Select(column => column.Slug)],
            post: action => Dispatcher.UIThread.Post(action)).Settle();
        Dispatcher.UIThread.RunJobs();
        return harness;
    }

    [AvaloniaFact]
    public void TargetDetailView_OpensOnTheNewestNight_Lit()
    {
        // The comp opens on the newest night, and the selected row is lit rather than coloured:
        // no accent hue carries state anywhere on this page.
        using var harness = Factory.Create().Settle();
        var view = new NightsLedgerPart { DataContext = harness.ViewModel };
        Show(view);

        var ledger = view.Named<ListBox>("NightsLedger");
        Assert.Same(harness.ViewModel.Sessions[0], ledger.SelectedItem);
        Assert.Same(harness.ViewModel.SelectedSession, ledger.SelectedItem);

        var selected = Assert.IsType<ListBoxItem>(ledger.ContainerFromIndex(0));
        Assert.True(selected.IsSelected);

        // The lit ink is ColorAccent, which is the comp's var(--lit) and a near-white in this
        // theme: light carries state, colour does not (coordinator ruling 3).
        var night = CellAt(LedgerRowAt(view, 0), 1);
        Assert.Equal(TokenColor(view, "ColorAccent"), ((ISolidColorBrush)night.Foreground!).Color);
        Assert.NotEqual(
            TokenColor(view, "ColorAccent"),
            ((ISolidColorBrush)CellAt(LedgerRowAt(view, 1), 1).Foreground!).Color);
    }

    [AvaloniaFact]
    public void TheList_HasTheCheckTheDateTheTallyTheFrameCountAndTheCustomColumnsOnly()
    {
        // The row is the box, the date, the night's tally bar, its frame count and the custom
        // columns; the metric and filter columns, the totals row and the outlier marks stay gone,
        // and the two new columns take no heading. Red against any of them left in the markup.
        using var harness = Factory.Create().Settle();
        var view = AtItsOwnWidth(harness.ViewModel);
        Show(view);

        var header = view.Named<TableRow>("LedgerHeaderRow");
        Assert.Equal(["check", "date", "custom"], header.Children.Select(TableRow.GetCol));
        Assert.Equal(["check", "date", "grade", "frames", "custom"], LedgerRowAt(view, 0).Children.Select(TableRow.GetCol));

        var texts = view.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text ?? "").ToList();
        foreach (var gone in new[] { "Hours", "Frames", "HFR px", "Ecc", "FWHM \"", "RMS \"", "Stars", "Filters" })
        {
            Assert.DoesNotContain(gone, texts);
        }

        Assert.DoesNotContain(texts, text => text.Length > 4 && text.StartsWith("All ", StringComparison.Ordinal) && char.IsDigit(text[4]));
        Assert.Null(view.NamedOrNull<Control>("TotalsRow"));
    }

    [AvaloniaFact]
    public void EachNightRow_ShowsItsDateInTheMonoFaceAndItsFrameCount()
    {
        using var harness = Factory.Create().Settle();
        var view = AtItsOwnWidth(harness.ViewModel);
        Show(view);

        for (var index = 0; index < harness.ViewModel.Sessions.Count; index++)
        {
            var night = harness.ViewModel.Sessions[index];
            var row = LedgerRowAt(view, index);
            var date = row.Children.OfType<TextBlock>().Single(cell => TableRow.GetCol(cell) == "date");
            var frames = row.Children.OfType<TextBlock>().Single(cell => TableRow.GetCol(cell) == "frames");

            Assert.Equal(night.SessionDateText, date.Text);
            Assert.Contains("mono", date.Classes);
            Assert.Equal(night.FrameCountText, frames.Text);
            Assert.True(frames.IsEffectivelyVisible);
            Assert.Contains("tc-num", frames.Classes);
            Assert.NotNull(ToolTip.GetTip(frames));
        }
    }

    // Twelve frames scored across the bands: z of -2 and 0 are good, 1 is watch and 2 is reject.
    private static IReadOnlyList<FrameRow> GradedFrames(DateOnly date)
    {
        var none = new MetricGrade(null, null);
        return [.. NightPartsTestKit.Frames(12, date).Select((frame, index) =>
        {
            var z = new[] { -2d, 0d, 1d, 2d }[index % 4];
            return frame with
            {
                Eccentricity = 0.55d,
                DetectedStars = 900,
                Grading = new FrameGrading(
                    new MetricGrade(z, 2.10d), none, new MetricGrade(z, 0.40d), none, none, none, new MetricGrade(z, 1100d), none, none),
            };
        })];
    }

    [AvaloniaFact]
    public void TheTallyBar_ShowsTheOpenNightsCounts_AndIsTheBareTrackForANightNeverOpened()
    {
        // The bar reads the night's own frame table, which exists once the night has been opened.
        // Red against a bar that is blank for the open night, and against a row that loads a
        // night's frames only to draw its bar.
        var state = new TargetPageState();
        using var harness = Factory.Create(
            pageState: state,
            post: action => Dispatcher.UIThread.Post(action),
            nightDetail: date => Cards.PopulatedDetail(sessionDate: date) with { Frames = GradedFrames(date) },
            frameTable: detail => NightPartsTestKit.Table(detail.Frames, state)).Settle();
        var view = AtItsOwnWidth(harness.ViewModel);
        Show(view);
        SettleLoads(harness.ViewModel, []);

        var open = harness.ViewModel.Sessions[0];
        var table = open.FrameTable;
        Assert.NotNull(table);
        Assert.Equal((6, 3, 3), (table.GoodCount, table.WatchCount, table.RejectCount));
        var bar = LedgerRowAt(view, 0).Children.OfType<GradeBar>().Single();
        Assert.Equal((table.GoodCount, table.WatchCount, table.RejectCount), (bar.Good, bar.Watch, bar.Reject));
        Assert.Equal(table.TallyText, ToolTip.GetTip(bar));
        Assert.True(bar.IsEffectivelyVisible);
        Assert.True(bar.Bounds.Width > 0 && bar.Bounds.Height > 0);
        Assert.Equal(TokenColor(view, "ColorSuccess"), ((ISolidColorBrush)bar.GoodBrush!).Color);
        Assert.Equal(TokenColor(view, "ColorWarning"), ((ISolidColorBrush)bar.WatchBrush!).Color);
        Assert.Equal(TokenColor(view, "ColorError"), ((ISolidColorBrush)bar.RejectBrush!).Color);

        var unopened = harness.ViewModel.Sessions[1];
        var bare = LedgerRowAt(view, 1).Children.OfType<GradeBar>().Single();
        Assert.Null(unopened.FrameTable);
        Assert.Null(unopened.Detail);
        Assert.Equal((0, 0, 0), (bare.Good, bare.Watch, bare.Reject));
        Assert.Null(ToolTip.GetTip(bare));
        Assert.NotNull(bare.TrackBrush);
    }

    [AvaloniaFact]
    public void TheHeader_IsOneLine_TitleCountHelpThenSortExportAndTheChevron()
    {
        // Red against a second header line, a lost help glyph, or a count that is not the list's.
        using var harness = Factory.Create().Settle();
        var view = AtItsOwnWidth(harness.ViewModel);
        Show(view);

        var title = view.Named<StackPanel>("LedgerTitle");
        var actions = view.Named<StackPanel>("LedgerActions");
        Assert.Equal(
            ["LedgerTitleText", "LedgerNightCount", null],
            title.Children.Select(child => child.Name));
        Assert.Equal("target.nights", Assert.IsType<HelpButton>(title.Children[2]).Topic);
        Assert.Equal(["LedgerSortNote", "ExportButton", "CollapseChevron"], actions.Children.Select(child => child.Name));
        Assert.Equal(
            harness.ViewModel.Sessions.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            view.Named<TextBlock>("LedgerNightCount").Text);
        Assert.NotNull(ToolTip.GetTip(view.Named<Control>("LedgerSortNote")));

        var header = view.Named<Grid>("LedgerHeader");
        var middle = header.Bounds.Height / 2d;
        foreach (var item in title.Children.Concat(actions.Children))
        {
            Assert.True(item.IsEffectivelyVisible, $"{item.Name ?? item.GetType().Name} is not drawn");
            var centre = item.TranslatePoint(new Point(0, item.Bounds.Height / 2d), header)!.Value.Y;
            Assert.Equal(middle, centre, 2d);
        }

        Assert.True(header.Bounds.Height <= 32d, $"the header is {header.Bounds.Height} px tall, more than one line");
    }

    [AvaloniaFact]
    public void Collapsed_ThePartIsTheRail_TheChevronOverOneButtonPerNight()
    {
        // Red against a rail wider than its figure, a list still drawn beside it, or a rail that
        // is drawn while the list is open.
        using var harness = Factory.Create().Settle();
        var view = AtItsOwnWidth(harness.ViewModel);
        Show(view);
        var rail = view.Named<ItemsControl>("RailNights");
        Assert.False(rail.IsEffectivelyVisible);
        var narrow = view.NarrowWidth;
        var open = view.OpenWidth;

        view.IsCollapsed = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(NightsLedgerPart.RailWidth, view.CollapsedWidth);
        Assert.Equal(NightsLedgerPart.RailWidth, view.Bounds.Width, 0.5);
        Assert.True(rail.IsEffectivelyVisible);
        Assert.False(view.Named<ListBox>("NightsLedger").IsEffectivelyVisible);
        Assert.False(view.Named<StackPanel>("LedgerTitle").IsEffectivelyVisible);
        Assert.False(view.Named<Button>("ExportButton").IsEffectivelyVisible);
        var chevron = view.Named<Button>("CollapseChevron");
        Assert.True(chevron.IsEffectivelyVisible);
        Assert.Same(chevron, view.CollapseToggle);

        var nights = rail.GetRealizedContainers().Select(container => container.GetVisualDescendants().OfType<Button>().Single()).ToList();
        Assert.Equal(harness.ViewModel.Sessions.Count, nights.Count);
        foreach (var night in nights)
        {
            Assert.Equal(NightsLedgerPart.RailWidth, night.Bounds.Width, 0.5);
            var day = night.GetVisualDescendants().OfType<TextBlock>().Single();
            Assert.Equal(2, day.Text!.Length);
            Assert.DoesNotContain(day.TextLayout.TextLines, line => line.HasCollapsed);
            Assert.True(day.Bounds.Width <= night.Bounds.Width - 2d, $"the day is {day.Bounds.Width} px in a {night.Bounds.Width} px button");
        }

        Assert.True(
            chevron.TranslatePoint(new Point(0, chevron.Bounds.Height), view)!.Value.Y <= nights[0].TranslatePoint(default, view)!.Value.Y + 0.5,
            "the chevron is not over the night buttons");

        // The open form's widths are kept while the rail hides it, so the divider can open again.
        Assert.Equal(narrow, view.NarrowWidth);
        Assert.Equal(open, view.OpenWidth);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheList_FollowsTheTableConventions(bool extraLarge)
    {
        // The spine's census at the shipped window and at general.text_size "x-large" (20 px root).
        using var harness = WithColumns(CustomColumnType.Text, CustomColumnType.Boolean);
        var view = AtItsOwnWidth(harness.Page);
        var window = new Window { Width = 1280, Height = 800, Content = view };
        if (extraLarge)
        {
            window.FontSize = 20d;
        }

        window.Show();
        Dispatcher.UIThread.RunJobs();

        TableAssert.Conventions(view);
    }

    [AvaloniaFact]
    public void AnEmptyTextCell_ShowsAFaintDash_AndACheckCellIsCentred()
    {
        // Spec.md, Nights list: "-" for an empty custom text cell, and centred check box cells.
        using var harness = WithColumns(CustomColumnType.Text, CustomColumnType.Boolean);
        var view = AtItsOwnWidth(harness.Page);
        Show(view);

        // Row 0 is the lit row, whose accent ink the watermark would otherwise inherit.
        foreach (var index in new[] { 0, 1 })
        {
            var box = LedgerRowAt(view, index).GetVisualDescendants().OfType<TextBox>().First(control => control.IsEffectivelyVisible);
            Assert.Equal(MetricText.Missing, box.Watermark);
            var dash = box.GetVisualDescendants().OfType<TextBlock>().First(block => block.Text == MetricText.Missing && block.IsEffectivelyVisible);
            Assert.Equal(TokenColor(view, "ColorTextTertiary"), ((ISolidColorBrush)dash.Foreground!).Color);
        }

        var row = LedgerRowAt(view, 1);
        var strip = row.Children.OfType<ItemsControl>().Single();
        var check = strip.GetRealizedContainers().Last();
        var checkBox = check.GetVisualDescendants().OfType<CheckBox>().First(control => control.IsEffectivelyVisible);
        var cellCentre = check.TranslatePoint(new Point(check.Bounds.Width / 2d, 0), view)!.Value.X;
        var boxCentre = checkBox.TranslatePoint(new Point(checkBox.Bounds.Width / 2d, 0), view)!.Value.X;
        Assert.Equal(cellCentre, boxCentre, 0.5);
    }

    [AvaloniaFact]
    public void OpenWidth_IsTheTablesNaturalWidth_AndNarrowWidth_IsTheFixedColumns()
    {
        using var harness = WithColumns(CustomColumnType.Text, CustomColumnType.Boolean, CustomColumnType.Dropdown);
        var view = AtItsOwnWidth(harness.Page);
        Show(view);

        var header = view.Named<TableRow>("LedgerHeaderRow");
        var fixedColumns = header.ColumnDefinitions.Take(4).Sum(column => column.ActualWidth);
        Assert.Equal(Math.Max(fixedColumns, view.TitleLineWidth), view.NarrowWidth, 0.5);
        Assert.Equal(header.ColumnDefinitions.Sum(column => column.ActualWidth), view.OpenWidth, 0.5);
        Assert.True(view.OpenWidth > view.NarrowWidth + 1d, "the custom columns add no travel");

        // The fixed columns end at the frame count: the narrowest open form covers nothing of it.
        var frames = LedgerRowAt(view, 0).Children.OfType<TextBlock>().Single(cell => TableRow.GetCol(cell) == "frames");
        Assert.Equal(fixedColumns - TableMetrics.Gutter, frames.TranslatePoint(new Point(frames.Bounds.Width, 0), header)!.Value.X, 0.5);

        var date = CellAt(LedgerRowAt(view, 0), 1);
        Assert.DoesNotContain(date.TextLayout.TextLines, line => line.HasCollapsed);
    }

    [AvaloniaFact]
    public void OpenWidth_IsNeverNarrowerThanTheTitleLine()
    {
        // Ruling R8: with no custom column the table is a box and a date, narrower than the title
        // line; open is the title line's width, so the line is drawn whole on one line.
        using var harness = Factory.Create().Settle();
        var view = AtItsOwnWidth(harness.ViewModel);
        Show(view);

        var title = view.Named<StackPanel>("LedgerTitle");
        var actions = view.Named<StackPanel>("LedgerActions");
        var table = view.Named<SlideOverViewport>("LedgerViewport").NaturalWidth;
        Assert.True(view.OpenWidth > table + 1d, $"the title line is no wider than the {table} px table, so this case cannot fail");

        view.Width = view.OpenWidth;
        Dispatcher.UIThread.RunJobs();

        Assert.True(
            title.Bounds.Right <= actions.Bounds.Left + 0.5,
            $"the title ends at {title.Bounds.Right} and the actions start at {actions.Bounds.Left}");
        Assert.Equal(title.Bounds.Center.Y, actions.Bounds.Center.Y, 1.5);
    }

    [AvaloniaFact]
    public void SwitchingAColumnOff_ShrinksOpenWidth_AndRaisesExtentsChanged()
    {
        // A shared size group only grows, so the strip's group starts a new generation when the
        // drawn set changes. Red against a strip that keeps the switched-off column's width.
        using var harness = WithColumns(CustomColumnType.Text, CustomColumnType.Text, CustomColumnType.Text, CustomColumnType.Text);
        var view = AtItsOwnWidth(harness.Page);
        Show(view);

        var open = view.OpenWidth;
        Assert.Equal(view.Named<SlideOverViewport>("LedgerViewport").NaturalWidth, open);
        var heading = view.Named<ItemsControl>("LedgerCustomHead").GetRealizedContainers().Last().Bounds.Width;
        var raised = 0;
        view.ExtentsChanged += (_, _) => raised++;

        var hidden = harness.Page.LedgerCustomHeadings.Last().Slug;
        harness.Columns.Write(DisplaySettings.LedgerHiddenTableId, [hidden]);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(3, harness.Page.LedgerCustomHeadings.Count);
        Assert.Equal(open - heading, view.OpenWidth, 0.5);
        Assert.True(raised > 0, "the extents moved and nothing was told");
    }

    [AvaloniaFact]
    public async Task TargetDetailView_AReload_KeepsTheSelectedNight_WithTheLedgerBound()
    {
        // Review P2-1. The view-model case cannot see this: Sessions.Clear() raises a Reset, the
        // bound ListBox writes its own selection back before the refill finishes, and a page that
        // resolved the kept night from SelectedSession after the diff always landed on the newest
        // one. Only a shown page with the ledger attached can fail.
        // The post seam goes to the dispatcher rather than running inline: a publish reaches bound
        // controls through NotifyActionState, and Button.Command calls VerifyAccess, so a shown
        // page cannot be published to from the thread pool.
        using var harness = Factory.Create(post: action => Dispatcher.UIThread.Post(action)).Settle();
        var view = new NightsLedgerPart { DataContext = harness.ViewModel };
        Show(view);

        var ledger = view.Named<ListBox>("NightsLedger");
        ledger.SelectedItem = harness.ViewModel.Sessions[1];
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Factory.FirstSession, harness.ViewModel.SelectedSession!.SessionDate);

        // A page reload through the production path: a changed re-resolve calls Load, which
        // republishes and runs the whole session diff.
        await harness.ViewModel.ReResolveCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        harness.Settle();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Factory.FirstSession, harness.ViewModel.SelectedSession!.SessionDate);
        Assert.Same(harness.ViewModel.SelectedSession, ledger.SelectedItem);
        Assert.Same(harness.ViewModel.Sessions[1], ledger.SelectedItem);
    }

    [AvaloniaFact]
    public void TargetDetailView_EachNightRow_CarriesACheckBox()
    {
        using var harness = Factory.Create().Settle();
        var view = new NightsLedgerPart { DataContext = harness.ViewModel };
        ShowAtThePagesAllotment(view);

        for (var index = 0; index < harness.ViewModel.Sessions.Count; index++)
        {
            var box = LedgerRowAt(view, index).Children.OfType<CheckBox>().Single();
            Assert.Equal(0, Grid.GetColumn(box));
            Assert.True(box.IsEffectivelyVisible);
            Assert.False(box.IsChecked);
        }

        harness.ViewModel.Sessions[0].IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.True(LedgerRowAt(view, 0).Children.OfType<CheckBox>().Single().IsChecked);
    }

    [AvaloniaFact]
    public void TargetDetailView_TheHeaderBox_IsTriState()
    {
        using var harness = Factory.Create().Settle();
        var view = new NightsLedgerPart { DataContext = harness.ViewModel };
        ShowAtThePagesAllotment(view);

        var box = view.Named<CheckBox>("LedgerSelectAllBox");
        Assert.True(box.IsThreeState);
        Assert.Equal(0, Grid.GetColumn(box));
        Assert.False(box.IsChecked);

        harness.ViewModel.Sessions[0].IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(box.IsChecked);

        harness.ViewModel.Sessions[1].IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(box.IsChecked);

        // Spec 12.4: it clears when any are checked, rather than inverting.
        box.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(box.IsChecked);
        Assert.Empty(harness.ViewModel.SelectedNights);
    }

    [AvaloniaFact]
    public void TargetDetailView_CheckingARow_DoesNotLightIt()
    {
        // Spec 12.4: checking a night does not select it. The box swallows its own pointer press
        // so the ListBoxItem beneath it never reads the click as a selection.
        using var harness = Factory.Create().Settle();
        var view = new NightsLedgerPart { DataContext = harness.ViewModel };
        ShowAtThePagesAllotment(view);

        var window = Assert.IsType<Window>(view.GetVisualRoot());
        var lit = harness.ViewModel.SelectedSession;
        Assert.Same(harness.ViewModel.Sessions[0], lit);

        var box = LedgerRowAt(view, 1).Children.OfType<CheckBox>().Single();
        var point = box.TranslatePoint(new Point(box.Bounds.Width / 2d, box.Bounds.Height / 2d), window);
        Assert.NotNull(point);

        window.MouseDown(point!.Value, MouseButton.Left);
        window.MouseUp(point.Value, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        // The box took the click, the row did not.
        Assert.True(box.IsChecked);
        Assert.True(harness.ViewModel.Sessions[1].IsChecked);
        Assert.Same(lit, harness.ViewModel.SelectedSession);
    }

    [AvaloniaFact]
    public void AstroBinCsvMenuItem_LabelAndCommandFollowTheSelection()
    {
        using var page = BuildPage();
        var view = new NightsLedgerPart { DataContext = page };
        Show(view);

        var owner = view.Named<Button>("ExportButton");
        owner.Flyout!.ShowAt(owner);
        Dispatcher.UIThread.RunJobs();
        var item = Assert.IsType<MenuFlyout>(owner.Flyout)
            .Items.OfType<MenuItem>().First(m => m.Name == "AstroBinCsvMenuItem");

        Assert.Equal("AstroBin CSV", item.Header);
        Assert.False(item.Command!.CanExecute(null));

        page.Sessions[0].IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("AstroBin CSV (1)", item.Header);
        Assert.True(item.Command.CanExecute(null));
    }

    [AvaloniaFact]
    public void ExportButton_CarriesTheCheckedNightCount()
    {
        // Red if the button reads "Export" with nights checked, or keeps a count at zero.
        using var page = BuildPage();
        var view = new NightsLedgerPart { DataContext = page };
        Show(view);
        var button = view.Named<Button>("ExportButton");

        Assert.Equal("Export", button.Content);

        page.Sessions[0].IsChecked = true;
        page.Sessions[1].IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Export (2)", button.Content);

        page.Sessions[0].IsChecked = false;
        page.Sessions[1].IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Export", button.Content);
    }

    [AvaloniaFact]
    public void NightsLedgerPart_TheNightRowsCheckBox_IsCentredInItsColumn()
    {
        // The check column is the spine's CheckColumnWidth: the box plus a gutter each side, with
        // the box centred and never clipped.
        using var harness = Factory.Create().Settle();
        var view = AtItsOwnWidth(harness.ViewModel);
        ShowAtThePagesAllotment(view);

        var row = LedgerRowAt(view, 0);
        var box = row.Children.OfType<CheckBox>().Single();
        var column = row.ColumnDefinitions[0].ActualWidth;
        Assert.Equal(TableMetrics.CheckColumnWidth, column, 0.5);
        Assert.Equal(column / 2d, box.Bounds.X + box.Bounds.Width / 2d, 0.5);

        box.Measure(Size.Infinity);
        Assert.True(
            box.DesiredSize.Width <= column,
            $"the night row's check box needs {box.DesiredSize.Width} px and its column is {column} px, so the box is clipped");
    }
}
