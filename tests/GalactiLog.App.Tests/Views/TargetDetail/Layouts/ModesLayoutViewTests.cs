using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Text.Json;
using GalactiLog.App.Tests.TestSupport;
using GalactiLog.App.Tests.Views.TargetDetail.Parts;
using GalactiLog.App.Controls;
using GalactiLog.App.Controls.Table;
using GalactiLog.App.Tests.ViewModels;
using GalactiLog.App.ViewModels.TargetDetail;
using GalactiLog.App.Views.TargetDetail;
using GalactiLog.App.Views.TargetDetail.Layouts;
using GalactiLog.App.Views.TargetDetail.Parts;
using GalactiLog.Core.Phd2;
using GalactiLog.Core.Settings;
using GalactiLog.Data.Queries;
using Xunit;
using Xunit.Abstractions;
using static GalactiLog.App.Tests.TestSupport.TargetLayoutProbes;
using Cards = GalactiLog.App.Tests.TestSupport.SessionCardViewModelTestFactory;
using Factory = GalactiLog.App.Tests.TestSupport.TargetDetailViewModelTestFactory;
using Rows = GalactiLog.App.Tests.ViewModels.NightFilterMatrixViewModelTests;

namespace GalactiLog.App.Tests.Views.TargetDetail.Layouts;

// Layout C, Question Modes (spec 6.1).
public sealed class ModesLayoutViewTests(ITestOutputHelper output)
{
    private const double NarrowWidth = 1232;

    // The compact sidebar, which the window-width breakpoint once picked at NarrowWidth (R1).
    private static TargetPageSettings Compact => StoredModes("{\"sidebar_width\":472}");

    // Every case mounts through this, so every settle and every teardown waits for the pending loads.
    private sealed class Mounted : IDisposable
    {
        public required TargetDetailViewModel Page { get; init; }
        public required IDisposable Owner { get; init; }
        public required ModesLayoutView View { get; init; }
        public required Window Window { get; init; }
        public IDisposable? Night { get; set; }

        // Nights a case swaps in after the first, disposed with it.
        public List<Cards.Harness> MoreNights { get; } = [];

        public Factory.Harness Harness => (Factory.Harness)Owner;

        public List<Func<DisplaySettings, DisplaySettings>> DisplayWrites
            => Owner is LedgerPage ledger ? ledger.DisplayWrites : Harness.DisplayWrites;

        private SessionCardViewModel?[] Nights => [(Night as Cards.Harness)?.Card, .. MoreNights.Select(night => night.Card)];

        public void Settle() => SettleLoads(Page, Nights);

        public void Dispose()
        {
            SettleLoads(Page, Nights);
            Window.Close();
            SettleLoads(Page, Nights);
            Night?.Dispose();
            MoreNights.ForEach(night => night.Dispose());
            Owner.Dispose();
        }
    }

    // inShell: the shell hosts the layout, so the page's IsWide follows the window as in the app.
    private static Mounted MountOn(TargetDetailViewModel page, IDisposable owner, double width, double height, bool inShell = false)
    {
        var view = new ModesLayoutView();
        Control content = view;
        if (inShell)
        {
            var shell = new TargetDetailView { DataContext = page };
            shell.Named<ContentControl>("LayoutHost").Content = view;
            content = shell;
        }
        else
        {
            view.DataContext = page;
        }

        var window = new Window { Width = width, Height = height, Content = content };
        window.Show();
        var mounted = new Mounted { Page = page, Owner = owner, View = view, Window = window };
        mounted.Settle();
        return mounted;
    }

    private static void SettleLoads(TargetDetailViewModel page, IReadOnlyList<SessionCardViewModel?> nights)
        => TargetPartHost.SettleLoads(page, nights);

    // realNight: Night review shows a night with 40 frames, a frame table, a metric chart and a
    // guide graph, which the page factory's own nights do not carry. A null width mounts wide at
    // 1900; NarrowWidth mounts the compact sidebar unless a stored record is given.
    private static Mounted Mount(
        double? width = null,
        double height = 900,
        bool fullNight = true,
        bool realNight = false,
        Func<string, GalactiLog.Data.Queries.TargetDetail?>? get = null,
        int findings = 0,
        bool twoRigs = false,
        TargetPageSettings? stored = null)
    {
        // Publishes reach the UI thread through the dispatcher, as the app's post does, so no card
        // rewrites its rig cells on a pool thread while the layout reads them.
        // 1232 and 1280 mount the compact sidebar the window-width breakpoint once picked there, so
        // the common-window pins keep the geometry they describe.
        stored ??= width is NarrowWidth or 1280d ? Compact : null;
        var harness = Factory.Create(get: get, fullNight: fullNight, targetPage: stored, post: action => Dispatcher.UIThread.Post(action)).Settle();
        var mounted = MountOn(harness.ViewModel, harness, width ?? 1900, height);
        if (realNight)
        {
            var night = RealNight(harness, findings, twoRigs: twoRigs);
            mounted.Night = night;
            mounted.View.Named<Control>("NightReviewRegion").DataContext = night.Card;
            mounted.Settle();
        }

        return mounted;
    }

    // Night filter rows on both nights, so the Compare and Integration tables have content: Ha,
    // OIII and filters - 2 more, each row split over the given number of exposure lengths.
    private static GalactiLog.Data.Queries.TargetDetail WithNightFilters(int filters = 2, int lengths = 1)
    {
        var names = new[] { "Ha", "OIII" }.Concat(Enumerable.Range(1, filters - 2).Select(n => $"X{n}")).ToList();
        (double, int)[] exposures = [.. Enumerable.Range(1, lengths).Select(n => (60d * n, 2))];
        var seconds = exposures.Sum(e => e.Item1 * e.Item2);
        var rows = names.SelectMany(name => new[] { Factory.LastSession, Factory.FirstSession }
            .Select(night => Rows.Row(night, name, seconds, 2 * lengths, exposures, hfr: 2.2d, stars: 1_400d))).ToList();
        var totals = Factory.PopulatedTotals() with
        {
            FiltersUsed = names,
            IntegrationSecondsByFilter = names.ToDictionary(name => name, _ => 2 * seconds),
        };
        return Factory.PopulatedDetail(totals: totals) with { NightFilters = rows };
    }

    // A page whose Nights list draws the given custom columns, mounted with the stored record.
    private static Mounted MountWithColumns(
        double width, double height, TargetPageSettings? stored, bool inShell, params CustomColumnType[] types)
    {
        var columns = types
            .Select((type, index) => CustomColumnTestFactory.Define(
                "Col " + (index + 1), type, CustomColumnScope.Session, type == CustomColumnType.Dropdown ? ["High"] : [], order: index))
            .ToList();
        var harness = LedgerPage.Create(
            columns: columns,
            ledgerKeys: [.. columns.Select(column => column.Slug)],
            post: action => Dispatcher.UIThread.Post(action),
            targetPage: stored).Settle();
        Dispatcher.UIThread.RunJobs();
        return MountOn(harness.Page, harness, width, height, inShell);
    }

    private static Mounted MountWithTwoColumns(TargetPageSettings? stored = null)
        => MountWithColumns(1900, 900, stored, inShell: false, CustomColumnType.Text, CustomColumnType.Text);

    private static Color InkOf(Grid row) => ((ISolidColorBrush)TargetPartHost.CellAt(row, 1).Foreground!).Color;

    [AvaloniaFact]
    public void TheLitRowAndACheckedRow_CarryDistinctMarks()
    {
        // Spec 5.6: red if checking a night lights it, or the lit night draws as checked.
        using var mounted = Mount();
        var page = mounted.Harness.ViewModel;
        page.Sessions[1].IsChecked = true;
        mounted.Settle();
        var ledger = mounted.View.Named<NightsLedgerPart>("NightsLedgerPart");
        var lit = TargetPartHost.LedgerRowAt(ledger, 0);
        var checkedRow = TargetPartHost.LedgerRowAt(ledger, 1);

        Assert.Same(page.Sessions[0], page.SelectedSession);
        Assert.False(lit.Children.OfType<CheckBox>().Single().IsChecked);
        Assert.True(checkedRow.Children.OfType<CheckBox>().Single().IsChecked);
        var accent = TargetPartHost.TokenColor(ledger, "ColorAccent");
        Assert.Equal(accent, InkOf(lit));
        Assert.NotEqual(accent, InkOf(checkedRow));
    }

    [AvaloniaFact]
    public void FreshMount_IsNightReview()
    {
        using var mounted = Mount();

        Assert.Equal(TargetPageMode.NightReview, mounted.View.Mode);
        Assert.True(mounted.View.Named<ToggleButton>("NightReviewButton").IsChecked);
        Assert.True(mounted.View.Named<Control>("NightReviewRegion").IsEffectivelyVisible);
        Assert.False(mounted.View.Named<Control>("CompareNightsRegion").IsEffectivelyVisible);
        Assert.False(mounted.View.Named<Control>("IntegrationRegion").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void ModeButtons_ShowTheirRegionAndHideTheOthers()
    {
        using var mounted = Mount();
        var view = mounted.View;
        (string Button, TargetPageMode Mode, string Region)[] modes =
        [
            ("CompareNightsButton", TargetPageMode.CompareNights, "CompareNightsRegion"),
            ("IntegrationButton", TargetPageMode.Integration, "IntegrationRegion"),
            ("NightReviewButton", TargetPageMode.NightReview, "NightReviewRegion"),
        ];

        foreach (var (buttonName, mode, regionName) in modes)
        {
            var button = view.Named<ToggleButton>(buttonName);
            button.Command!.Execute(button.CommandParameter);
            mounted.Settle();

            Assert.Equal(mode, view.Mode);
            foreach (var (other, _, otherRegion) in modes)
            {
                Assert.Equal(otherRegion == regionName, view.Named<Control>(otherRegion).IsEffectivelyVisible);
                Assert.Equal(other == buttonName, view.Named<ToggleButton>(other).IsChecked);
            }
        }

        view.Mode = TargetPageMode.CompareNights;
        mounted.Settle();
        Assert.True(view.Named<TrendChartPart>("TrendChartPart").Named<ContentControl>("TargetChartRegion").IsEffectivelyVisible);
        view.Mode = TargetPageMode.Integration;
        mounted.Settle();
        Assert.True(view.Named<IntegrationBarsPart>("IntegrationBarsPart").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void CheckedSwitch_IsDisabledWithNothingChecked_AndOpensOnAll()
    {
        using var mounted = Mount();
        mounted.View.Mode = TargetPageMode.CompareNights;
        mounted.Settle();
        var page = mounted.Harness.ViewModel;
        var checkedOnly = mounted.View.Named<ToggleButton>("CheckedNightsToggle");

        Assert.False(page.TargetChart.CheckedOnly);
        Assert.True(mounted.View.Named<ToggleButton>("AllNightsToggle").IsChecked);
        Assert.False(checkedOnly.IsEffectivelyEnabled);

        page.Sessions[0].IsChecked = true;
        mounted.Settle();
        Assert.True(checkedOnly.IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public void CheckedSwitch_PlotsOnlyTheCheckedNights()
    {
        using var mounted = Mount();
        mounted.View.Mode = TargetPageMode.CompareNights;
        var page = mounted.Harness.ViewModel;
        Assert.True(page.Sessions.Count > 1);
        // The fresh profile plots the newest night only (default_chart_sessions 1).
        page.TargetChart.ShowAllSessions = true;
        page.Sessions[0].IsChecked = true;
        mounted.Settle();

        TargetPartHost.Click(mounted.Window, mounted.View.Named<ToggleButton>("CheckedNightsToggle"));

        Assert.True(page.TargetChart.CheckedOnly);
        Assert.Equal(1, page.TargetChart.PlottedSessionCount);

        page.Sessions[1].IsChecked = true;
        mounted.Settle();
        Assert.Equal(2, page.TargetChart.PlottedSessionCount);
    }

    [AvaloniaTheory]
    [InlineData(null, 900d)]
    [InlineData(1552d, 852d)]
    [InlineData(NarrowWidth, 720d)]
    public void ThePageDoesNotScroll_AndNoRegionHasTwoScrollBars(double? width, double height)
    {
        // Red if the shell puts the layout inside a scroll viewer, any mode's content outside a
        // scroll viewer runs past the layout's height, or a region shows a second vertical bar.
        var harness = Factory.Create(fullNight: true, post: action => Dispatcher.UIThread.Post(action)).Settle();
        using (var shelled = MountOn(harness.ViewModel, harness, width ?? 1900, height, inShell: true))
        {
            Assert.Empty(shelled.View.GetVisualAncestors().OfType<ScrollViewer>());
        }

        using var mounted = Mount(width, height, realNight: true);
        var view = mounted.View;

        foreach (var mode in Enum.GetValues<TargetPageMode>())
        {
            view.Mode = mode;
            mounted.Settle();
            Assert.True(Overflow(view) <= 0.5, $"{mode} runs {Overflow(view)} past the layout's {view.Bounds.Height}");
            // Compare nights holds two scrollers side by side in time, the lanes and the table, whose
            // bar is always shown (spec.md item 8), so each is counted on its own.
            foreach (var region in new[] { "LeftColumn", "LanesRegion", "FramesRegion", "TrendChartPart", "CompareTableHost", "IntegrationRegion" })
            {
                var bars = VerticalBars(view.Named<Control>(region));
                Assert.True(bars <= 1, $"{region} in {mode} shows {bars} vertical scroll bars");
            }
        }
    }

    // The frames keep their rows at rest: the night lane is one card of 180 at most, and on a short
    // window it gives height back, down to its floor, before the table has fewer than six rows. 10
    // rows measure at 852 (the lane at its default) and 6 at the 720 pixel height floor at both
    // widths (the lane at 154 at 1280, and at 130 at 1232, whose narrower right region wraps the
    // frames toolbar); at 600 the lane is at its floor and 3 rows are left.
    [AvaloniaTheory]
    [InlineData(1552d, 852d, 10)]
    [InlineData(1280d, 720d, 6)]
    [InlineData(NarrowWidth, 720d, 6)]
    [InlineData(1280d, 600d, 3)]
    public void NightReview_TheFramesTableKeepsItsRows_AndTheLanesScrollInTheirOwnRegion(double width, double height, int least)
    {
        // Red if the frames table is left fewer rows than its floor at this size, the lanes do not
        // scroll in their own region, or anything outside a scroll viewer runs past the layout.
        using var mounted = Mount(width, height, realNight: true);
        var view = mounted.View;
        var rows = view.Named<FramesPart>("FramesPart").Named<ListBox>("FrameRows");
        var first = rows.ContainerFromIndex(0);
        Assert.NotNull(first);
        output.WriteLine($"{width} x {height}: rows {rows.Bounds.Height / first!.Bounds.Height:0.##} of {first.Bounds.Height}, lane {view.Named<Control>("LaneCard").Bounds.Height}");
        Assert.True(rows.Bounds.Height >= (least * first!.Bounds.Height) - 0.5,
            $"the frames table is {rows.Bounds.Height} tall for rows of {first.Bounds.Height} at {width} x {height}");
        Assert.Equal(1, VerticalBars(view.Named<Control>("LanesRegion")));
        Assert.True(Overflow(view) <= 0.5, $"the layout's content runs {Overflow(view)} past its {view.Bounds.Height}");
    }

    [AvaloniaFact]
    public void NightReview_At720_TheWholeLaneIsInTheLanesViewportAtRest_AndIsOneCard()
    {
        // Red if the lanes region is too short to show the lane (its header line, the plot and the
        // timeline under it) without scrolling, the lane is under its floor, or the chart and the
        // timeline are no longer one card with the timeline under the plot at the plot's x.
        using var mounted = Mount(NarrowWidth, 720, realNight: true);
        CloseNightMetrics(mounted);
        var view = mounted.View;
        var lanes = view.Named<ScrollViewer>("LanesRegion");
        var card = view.Named<Border>("LaneCard");
        var lane = BoundsIn(card, lanes);
        var timeline = BoundsIn(view.Named<NightTimelinePart>("NightTimelinePart"), lanes);
        var metrics = BoundsIn(view.Named<NightMetricsPart>("NightMetricsPart"), lanes);

        Assert.Equal(0d, lanes.Offset.Y);
        Assert.True(lane.Top >= 0d && lane.Bottom <= lanes.Bounds.Height + 0.5,
            $"the lane spans {lane.Top} to {lane.Bottom} in a {lanes.Bounds.Height} viewport");
        Assert.True(lane.Height >= ModesLayoutView.ChartFloor - 0.5, $"the lane is {lane.Height} tall");
        Assert.Contains("card", card.Classes);
        Assert.Contains(card, view.Named<NightTimelinePart>("NightTimelinePart").GetVisualAncestors());
        Assert.Contains(card, view.Named<NightMetricsPart>("NightMetricsPart").GetVisualAncestors());
        Assert.Equal(metrics.Bottom, timeline.Top, 0.5);
        Assert.Equal(metrics.Left, timeline.Left, 0.5);
        Assert.Equal(metrics.Width, timeline.Width, 0.5);
        Assert.Equal(NightStrip.CompactHeight, timeline.Height, 0.5);
        Assert.True(timeline.Bottom <= lane.Bottom + 0.5, $"the timeline ends at {timeline.Bottom}, the lane at {lane.Bottom}");

        // The chart draws no card of its own inside the lane's.
        Assert.DoesNotContain("card", view.Named<NightMetricsPart>("NightMetricsPart").Named<Border>("ChartCard").Classes);
    }

    // The lane is whole at rest and gives its height back before the rows go: 180 while the table
    // has six rows and more, down to its floor of 124 on a shorter window, and only then fewer rows.
    // The plot is what the card leaves under its header line and over the timeline: 102 of 180,
    // 46 of 124.
    [AvaloniaTheory]
    [InlineData(1600d, 900d, 15, ModesLayoutView.ChartHeightDefault)]
    [InlineData(1280d, 800d, 10, ModesLayoutView.ChartHeightDefault)]
    [InlineData(1280d, 720d, 7, ModesLayoutView.ChartHeightDefault)]
    [InlineData(1280d, 660d, 6, 169d)]
    [InlineData(1280d, 600d, 5, ModesLayoutView.ChartFloor)]
    [InlineData(960d, 600d, 5, ModesLayoutView.ChartFloor)]
    public void NightReview_TheLaneIsWholeAtRest_AndGivesHeightBackBeforeTheRowsGo(double width, double height, int least, double lane)
    {
        // Red if the lane's plot is cut by the lanes viewport at rest, the lane is not the height
        // this size gives it, or the frames table shows fewer rows than this size keeps.
        using var mounted = Mount(width, height, realNight: true);
        CloseNightMetrics(mounted);
        var view = mounted.View;
        var lanes = view.Named<ScrollViewer>("LanesRegion");
        var card = view.Named<Control>("LaneCard");
        var plot = BoundsIn(view.Named<NightMetricsPart>("NightMetricsPart").Named<Control>("PlotHost"), lanes);
        var frames = view.Named<FramesPart>("FramesPart");
        var rows = frames.Named<ListBox>("FrameRows");
        var row = rows.ContainerFromIndex(0)!.Bounds.Height;
        var chrome = BoundsIn(frames.Named<Control>("FrameTableHeader"), frames).Top;
        output.WriteLine($"{width} x {height}: lanes {lanes.Bounds.Height}, lane {card.Bounds.Height}, plot {plot}, chrome {chrome}, rows {rows.Bounds.Height / row:0.##} of {row}");

        Assert.Equal(0d, lanes.Offset.Y);
        Assert.Equal(lane, card.Bounds.Height, 1d);
        Assert.True(plot.Height >= 40d - 0.5, $"the plot is {plot.Height} tall");
        Assert.True(plot.Top >= -0.5 && plot.Bottom <= lanes.Bounds.Height + 0.5,
            $"the plot spans {plot.Top} to {plot.Bottom} in a {lanes.Bounds.Height} lanes viewport");
        Assert.True(rows.Bounds.Height >= (least * row) - 0.5, $"the frames table is {rows.Bounds.Height} tall for rows of {row}");
        Assert.True(least >= ModesLayoutView.FrameRowsAtRest || card.Bounds.Height <= ModesLayoutView.ChartFloor + 1d,
            $"the lane keeps {card.Bounds.Height} while the table has {rows.Bounds.Height / row:0.##} rows");
        Assert.True(Overflow(view) <= 0.5, $"the layout's content runs {Overflow(view)} past its {view.Bounds.Height}");
    }

    [AvaloniaTheory]
    [InlineData(1280d, 720d)]
    [InlineData(1600d, 900d)]
    public void NightReview_ATwoRigNightWhoseDetailArrivesAfterTheFirstLayout_ShowsItsRigPillsWithoutASwitch(double width, double height)
    {
        // Red if, in the app's order (part laid out and its form applied, the night's detail and table
        // arriving later), the rig pills end in no host or a hidden one until a night switch. The
        // page's own selected night carries the two rigs and its table, so nothing is switched.
        TargetPageState? holder = null;
        var harness = Factory.Create(
            fullNight: false,
            post: action => Dispatcher.UIThread.Post(action),
            nightDetail: date => Cards.PopulatedDetail(sessionDate: date) with
            {
                Frames = [.. NightPartsTestKit.Frames(40, date).Select((frame, index) => frame with { Rig = index % 2 == 0 ? "Alpha / Cam" : "Bravo / Cam" })],
            },
            frameTable: detail => NightPartsTestKit.Table(detail.Frames, holder));
        holder = harness.TargetPage;
        using var mounted = MountOn(harness.ViewModel, harness, width, height, inShell: true);
        var view = mounted.View;
        var night = harness.ViewModel.SelectedSession!;

        var part = view.Named<FramesPart>("FramesPart");
        var pills = part.Named<ItemsControl>("RigPillRow");
        output.WriteLine($"compact {part.IsCompact}, parent {pills.Parent?.Name ?? pills.Parent?.GetType().Name}, visible {pills.IsVisible}, "
            + $"context {pills.DataContext?.GetType().Name}, same {ReferenceEquals(pills.DataContext, night)}, table {night.FrameTable is not null}, multi {night.FrameTable?.IsMultiRig}, items {pills.ItemCount}");
        Assert.True(pills.IsEffectivelyVisible && part.GetVisualDescendants().Contains(pills), "the rig pills are not shown on first load");
        Assert.Equal(2, pills.GetVisualDescendants().OfType<ToggleButton>().Count());
    }

    [AvaloniaTheory]
    [InlineData(1280d, 720d, 6, 740d)]
    [InlineData(1600d, 900d, 11, 0d)]
    public void NightReview_ATwoRigNightWithFourFindings_KeepsTheChartWholeAndItsRows_UnderTwoChromeLines(double width, double height, int least, double right)
    {
        // Red if a two-rig night with four findings cuts the chart, leaves fewer full frame rows than
        // this size keeps, or takes more than two lines of chrome above the column header. A
        // nonzero right is the right region's width the case pins, by narrowing the window: 740 is
        // what the old 472 px compact sidebar left beside it at 1280, and the Nights list is now
        // narrower than that sidebar.
        using var mounted = Mount(width, height, realNight: true, findings: 4, twoRigs: true);
        var view = mounted.View;
        if (right > 0d)
        {
            mounted.Window.Width -= view.Named<Control>("RightRegion").Bounds.Width - right;
            mounted.Settle();
            Assert.Equal(right, view.Named<Control>("RightRegion").Bounds.Width, 1d);
        }

        CloseNightMetrics(mounted);
        var lanes = view.Named<ScrollViewer>("LanesRegion");
        var plot = BoundsIn(view.Named<NightMetricsPart>("NightMetricsPart").Named<Control>("PlotHost"), lanes);
        var frames = view.Named<FramesPart>("FramesPart");
        var rows = frames.Named<ListBox>("FrameRows");
        var row = rows.ContainerFromIndex(0)!.Bounds.Height;
        var chrome = BoundsIn(frames.Named<Control>("FrameTableHeader"), frames).Top;
        output.WriteLine($"{width} x {height}: compact {frames.IsCompact}, lanes {lanes.Bounds.Height}, plot {plot}, chrome {chrome}, rows {rows.Bounds.Height / row:0.##} of {row}");

        Assert.True(plot.Height >= 40d - 0.5 && plot.Top >= -0.5 && plot.Bottom <= lanes.Bounds.Height + 0.5,
            $"the plot spans {plot.Top} to {plot.Bottom} in a {lanes.Bounds.Height} lanes viewport");
        var line = frames.Named<Control>("FramesChrome").Bounds.Height;
        var toolbar = frames.Named<Control>("FrameTableToolbar").Bounds.Height;
        output.WriteLine($"chrome line {line}, toolbar {toolbar}");
        Assert.True(line <= 30d, $"the chrome line is {line} tall, more than one line");
        NightPartsTestKit.AssertTheToolbarClipsNothing(frames);
        Assert.True(rows.Bounds.Height >= (least * row) - 0.5, $"the frames table is {rows.Bounds.Height} tall for rows of {row}");
    }

    [AvaloniaFact]
    public void NightReview_TwoNightSwitchesWithRebuiltTables_KeepTheRigPillsOnTheirLine()
    {
        // Red if a frame table rebuilt after a night switch (a night still loading, then loaded)
        // throws on taking the rig pills, draws without them, or leaves them off the form's line.
        using var mounted = Mount(1600, 900);
        var view = mounted.View;
        var pills = view.Named<FramesPart>("FramesPart").Named<ItemsControl>("RigPillRow");
        for (var pass = 1; pass <= 2; pass++)
        {
            var night = RealNight(mounted.Harness, twoRigs: true);
            mounted.MoreNights.Add(night);
            view.Named<Control>("NightReviewRegion").DataContext = night.Card;
            mounted.Settle();
            var frames = night.Card.Detail!.Frames;
            night.FrameTableResult = NightPartsTestKit.Table(frames, night.TargetPage);
            night.Card.Invalidate();
            night.Settle();
            mounted.Settle();

            var part = view.Named<FramesPart>("FramesPart");
            var table = part.GetVisualDescendants().OfType<FrameTableView>().Single();
            var host = part.IsCompact ? part.Named<Control>("FilterLineHost") : table.Named<Control>("FrameTableToolbar");
            Assert.Contains(host, pills.GetVisualAncestors());
            Assert.True(pills.IsEffectivelyVisible, $"the rig pills are hidden after switch {pass}");
            Assert.Equal(2, pills.GetVisualDescendants().OfType<ToggleButton>().Count());
        }
    }

    [AvaloniaTheory]
    [InlineData(720d)]
    [InlineData(640d)]
    public void CompareNights_At1280InTheShell_TheTableStartsBelowTheLanes(double height)
    {
        // Red if any part of the chart, its lanes viewport or a visible lane reaches below the top
        // of the table's host, so the table's night header row sits on the lanes.
        var harness = Factory.Create(get: _ => WithNightFilters(12), fullNight: true, post: action => Dispatcher.UIThread.Post(action)).Settle();
        using var mounted = MountOn(harness.ViewModel, harness, 1280, height, inShell: true);
        var view = mounted.View;
        view.Mode = TargetPageMode.CompareNights;
        mounted.Settle();
        var region = view.Named<Control>("CompareNightsRegion");
        var host = BoundsIn(view.Named<Control>("CompareTableHost"), region);
        var part = BoundsIn(view.Named<TrendChartPart>("TrendChartPart"), region);
        var lanes = LanesScrollOrNull(view)!;
        var viewport = BoundsIn(lanes, region);
        output.WriteLine($"region {region.Bounds}, chart {part}, lanes {viewport}, table host {host}");
        Assert.True(part.Bottom <= host.Top + 0.5, $"the chart ends at {part.Bottom}, the table starts at {host.Top}");
        Assert.True(viewport.Bottom <= host.Top + 0.5, $"the lanes end at {viewport.Bottom}, the table starts at {host.Top}");
        foreach (var chart in LaneCharts(view))
        {
            var box = BoundsIn(chart, region);
            output.WriteLine($"lane {box}");
            Assert.True(Math.Min(box.Bottom, viewport.Bottom) <= host.Top + 0.5, $"a lane is drawn to {Math.Min(box.Bottom, viewport.Bottom)}, the table starts at {host.Top}");
        }
    }

    [AvaloniaTheory]
    [InlineData(NarrowWidth, 720d)]
    [InlineData(1552d, 852d)]
    public void NightReview_TheFramesTableAndTheNightHeaderStayInsideTheLayout(double width, double height)
    {
        // Red if the right region is wider than the layout, so the frames table's viewport or the
        // night header's help glyph is drawn past the window's edge.
        using var mounted = Mount(width, height, realNight: true);
        var view = mounted.View;
        var frames = view.Named<FramesPart>("FramesPart");
        var viewport = frames.Named<ContentControl>("FrameTableRegion").GetVisualDescendants().OfType<ScrollViewer>()
            .First(viewer => viewer.HorizontalScrollBarVisibility == ScrollBarVisibility.Auto);
        var table = BoundsIn(viewport, view);
        output.WriteLine($"{width}: layout {view.Bounds.Width}, viewport {table}, rows {BoundsIn(frames.Named<ListBox>("FrameRows"), view)}");
        Assert.True(table.Right <= view.Bounds.Width + 0.5, $"the frames table's viewport ends at {table.Right} in a {view.Bounds.Width} layout");

        var glyphs = view.Named<NightHeaderPart>("NightHeaderPart").GetVisualDescendants()
            .OfType<HelpButton>().Where(glyph => glyph.IsEffectivelyVisible).ToList();
        Assert.NotEmpty(glyphs);
        foreach (var glyph in glyphs)
        {
            var bounds = BoundsIn(glyph, view);
            Assert.True(bounds.Right <= view.Bounds.Width + 0.5, $"a night header help glyph ends at {bounds.Right} in a {view.Bounds.Width} layout");
        }
    }

    [AvaloniaFact]
    public void CompareNights_OnOpening_PlotsEveryNight()
    {
        // Red if Compare nights keeps the fresh profile's newest-one cap.
        var middle = new DateOnly(2025, 6, 1);
        using var mounted = Mount(get: _ => Factory.PopulatedDetail(
            sessions: [Factory.Session(Factory.LastSession), Factory.Session(middle), Factory.Session(Factory.FirstSession)]));
        var page = mounted.Harness.ViewModel;
        Assert.Equal(3, page.Sessions.Count);

        var button = mounted.View.Named<ToggleButton>("CompareNightsButton");
        button.Command!.Execute(button.CommandParameter);
        mounted.Settle();

        Assert.Equal(3, page.TargetChart.PlottedSessionCount);
    }

    [AvaloniaFact]
    public void CompareNights_ANightWithNoMetrics_IsHidden_AndTheLineShowsIt()
    {
        // Red if the empty night is plotted, the line is missing or disabled with nothing checked
        // (the switch beside it is), or its button does not bring the night back.
        var middle = new DateOnly(2025, 6, 1);
        using var mounted = Mount(get: _ => Factory.PopulatedDetail(
            sessions: [Factory.Session(Factory.LastSession), Factory.SessionWithoutMetrics(middle), Factory.Session(Factory.FirstSession)]));
        var page = mounted.Harness.ViewModel;
        var button = mounted.View.Named<ToggleButton>("CompareNightsButton");
        button.Command!.Execute(button.CommandParameter);
        mounted.Settle();

        Assert.Equal(2, page.TargetChart.PlottedSessionCount);
        var line = mounted.View.Named<Control>("EmptyNightsLine");
        Assert.True(line.IsEffectivelyVisible);
        Assert.True(line.IsEffectivelyEnabled);
        Assert.Contains("1 night has no metrics.", line.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text));

        var show = mounted.View.Named<Button>("EmptyNightsButton");
        show.Command!.Execute(null);
        mounted.Settle();

        Assert.Equal(3, page.TargetChart.PlottedSessionCount);
        Assert.Equal("Hide them", show.Content);
    }

    [AvaloniaFact]
    public async Task TheSelectedFrame_IsMarkedAtTheTimelinesX_InTheChart_AndAPointPressSelectsIt()
    {
        // Spec 5.2 and 5.3: red if the per-frame chart's mark is more than 1 px off the timeline's
        // active tick, or a press on a chart point leaves the frames table and the strip on
        // another frame.
        using var mounted = Mount(1600, 900);
        var view = mounted.View;
        var night = RealNight(mounted.Harness, guideFromFirstFrame: true);
        mounted.Night = night;
        view.Named<Control>("NightReviewRegion").DataContext = night.Card;
        mounted.Settle();
        var strip = night.Card.NightStrip!;
        var table = (FrameTableViewModel)night.FrameTableResult!;
        table.SelectFrameAt(20);
        mounted.Settle();

        var timeline = view.Named<ContentControl>("NightStripRegion").GetVisualDescendants().OfType<NightStrip>().Single();
        var expected = timeline.TranslatePoint(new Point(timeline.GeometryFor(strip.Ticks.Single(tick => tick.FrameIndex == 20)).Rect.Center.X, 0), view)!.Value.X;

        var plot = view.Named<NightMetricsPart>("NightMetricsPart").GetVisualDescendants()
            .OfType<LiveChartsCore.SkiaSharpView.Avalonia.CartesianChart>().Single(chart => chart.Name == "Chart");
        var core = (LiveChartsCore.Chart)plot.CoreChart;
        for (var step = 0; step < 120 && core.DrawMarginSize.Width <= 0f; step++)
        {
            await Task.Delay(25);
            Dispatcher.UIThread.RunJobs();
        }

        var chart = (SessionChartViewModel)night.Card.Chart!;
        var mark = chart.Sections.Single(section => section.Xi is not null);
        var markX = plot.TranslatePoint(new Point(core.DrawMarginLocation.X + (mark.Xi!.Value * core.DrawMarginSize.Width), 0), view)!.Value.X;
        Assert.Equal(expected, markX, 1d);

        var pressed = strip.Ticks.Single(tick => tick.FrameIndex == 30);
        var entity = new LiveChartsCore.Defaults.MappedChartEntity
        {
            MetaData = new LiveChartsCore.Kernel.ChartEntityMetaData(_ => { }),
            Coordinate = new LiveChartsCore.Kernel.Coordinate(pressed.Fraction, 2d),
        };
        chart.PointPressedCommand.Execute(new[] { new LiveChartsCore.Kernel.ChartPoint(null!, null!, entity) });
        mounted.Settle();
        Assert.Equal(30, table.SelectedCaptureIndex);
        Assert.Equal(30, strip.ActiveFrame);
    }

    [AvaloniaFact]
    public void AnOutlierFrame_IsATallerTick_AndItsRowCarriesNoFill()
    {
        // Spec 5.4: red if an outlier's tick is no taller than an ordinary one, or its frame row
        // takes a background the ordinary row does not. Frame 0 is an outlier, frame 1 is not.
        using var mounted = Mount(realNight: true);
        var card = ((Cards.Harness)mounted.Night!).Card;
        var strip = mounted.View.Named<ContentControl>("NightStripRegion").GetVisualDescendants().OfType<NightStrip>().Single();
        var outlier = card.NightStrip!.Ticks.Single(tick => tick.FrameIndex == 0);
        var ordinary = card.NightStrip.Ticks.Single(tick => tick.FrameIndex == 1);
        Assert.True(outlier.IsOutlier && !ordinary.IsOutlier, "the fixture no longer marks frame 0 alone");
        Assert.True(strip.GeometryFor(outlier).Rect.Height > strip.GeometryFor(ordinary).Rect.Height,
            $"the outlier tick is {strip.GeometryFor(outlier).Rect.Height} tall, an ordinary one {strip.GeometryFor(ordinary).Rect.Height}");

        var rows = mounted.View.Named<FramesPart>("FramesPart").Named<ListBox>("FrameRows");
        var outlierRow = (ListBoxItem)rows.ContainerFromIndex(0)!;
        var ordinaryRow = (ListBoxItem)rows.ContainerFromIndex(1)!;
        Assert.True(((FrameRowViewModel)outlierRow.DataContext!).IsHfrOutlier);
        Assert.False(outlierRow.IsSelected || ordinaryRow.IsSelected);
        Assert.Equal(Fill(ordinaryRow), Fill(outlierRow));

        // The row's own borders only: the container's fill is the table's zebra, which follows
        // the item index (spec.md item 7) and so differs between rows 0 and 1 by design.
        static string Fill(ListBoxItem row) => string.Join(",", row.GetVisualDescendants().OfType<Border>()
            .Select(border => border.Background?.ToString() ?? "none"));
    }

    [AvaloniaFact]
    public void SelectingAFrameRow_MarksTheStripsActiveTick()
    {
        // The user's own bar, at the layout's wide width: 200 close-set ticks,
        // and the active one's drawn rectangle differs from an inactive one's in both height and
        // ink, asserted on the render geometry rather than on a property that merely holds the
        // index.
        var date = Factory.LastSession;
        var frames = NightPartsTestKit.Frames(200, date);
        var harness = Cards.Create(
            detail: Cards.PopulatedDetail(sessionDate: date) with { Frames = frames });
        var table = NightPartsTestKit.Table(frames);
        harness.FrameTableResult = table;

        harness.Card.IsExpanded = true;
        harness.Settle();

        using var mounted = Mount();
        mounted.Night = harness;
        mounted.View.Named<Control>("NightReviewRegion").DataContext = harness.Card;
        mounted.Settle();

        var strip = mounted.View.Named<ContentControl>("NightStripRegion")
            .GetVisualDescendants()
            .OfType<NightStrip>()
            .Single();

        // 101 and 1: neither is a multiple of 25, so neither is one of the fixture's own outlier
        // ticks (i % 25 == 0) and this stays a plain active-versus-ordinary comparison; the
        // active-and-outlier collision has its own case in NightStripActiveTickTests.
        table.SelectFrameAt(101);
        Dispatcher.UIThread.RunJobs();

        var activeTick = harness.Card.NightStrip!.Ticks.Single(tick => tick.FrameIndex == 101);
        var inactiveTick = harness.Card.NightStrip!.Ticks.Single(tick => tick.FrameIndex == 1);
        var activeGeometry = strip.GeometryFor(activeTick);
        var inactiveGeometry = strip.GeometryFor(inactiveTick);

        // A null Ink is still NotEqual to the filter's own brush, so without this the
        // ink half of the user's bar would pass vacuously if ColorTextPrimary failed to resolve.
        Assert.NotNull(activeGeometry.Ink);
        Assert.True(
            activeGeometry.Rect.Height > inactiveGeometry.Rect.Height,
            $"active height {activeGeometry.Rect.Height} did not exceed inactive height {inactiveGeometry.Rect.Height}");
        Assert.NotEqual(activeGeometry.Ink, inactiveGeometry.Ink);
    }

    [AvaloniaFact]
    public void ModesLayoutView_EveryTextBlock_RendersAtAReadableSize()
    {
        // A regression pin. Scales.axaml's FontSize* keys are ratios (0.500 to 0.786), not
        // point sizes: binding one to FontSize renders text at well under a pixel. Nothing here
        // sets FontSize; the four tier classes reach their size through the Multiply converter.
        using var mounted = Mount();
        var pane = mounted.View;

        var blocks = pane.GetVisualDescendants().OfType<TextBlock>().ToList();
        Assert.NotEmpty(blocks);
        Assert.All(blocks, block => Assert.True(
            block.FontSize >= 8,
            $"TextBlock '{block.Text}' renders at {block.FontSize}."));
    }

    [AvaloniaFact]
    public void ModesLayoutView_HoldsNoSessionNotes()
    {
        // The session notes moved to the Details drawer (night pane round): red if the layout still
        // carries the Session notes section or its box.
        using var mounted = Mount();
        var pane = mounted.View;

        Assert.Null(pane.NamedOrNull<Expander>("NotesSection"));
        Assert.Null(pane.NamedOrNull<TextBox>("SessionNotesTextBox"));
        Assert.DoesNotContain(pane.GetLogicalDescendants().OfType<Control>(), control => control is NightNotesPart);
    }

    // How far a visible descendant outside any scroll viewer reaches past the host's right edge.
    private static double RightOverflow(Control host)
        => host.GetVisualDescendants().OfType<Control>()
            .Where(child => child.IsEffectivelyVisible && child.Bounds.Width > 0
                && !child.GetVisualAncestors().TakeWhile(a => !ReferenceEquals(a, host)).OfType<ScrollViewer>().Any())
            .Select(child => (child.TranslatePoint(new Point(child.Bounds.Width, 0), host)?.X ?? 0d) - host.Bounds.Width)
            .DefaultIfEmpty(double.NegativeInfinity)
            .Max();

    private static ScrollViewer? LanesScrollOrNull(ModesLayoutView view)
        => view.Named<TrendChartPart>("TrendChartPart").NamedOrNull<ScrollViewer>("LanesScroll");

    private static List<Control> LaneCharts(ModesLayoutView view)
        => [.. view.Named<TrendChartPart>("TrendChartPart").GetVisualDescendants().OfType<ItemsControl>()
            .First(items => items.Name == "Lanes").GetRealizedContainers()];

    // No 1600 x 900 row here or in the two theories below. The right column is the window less the
    // same sidebar at 1280, 1600 and 1900 (840, 1160 and 1460 px, measured), and its frames region
    // is wide chrome (FramesColumn.WideWidth) at all three, so 1280 x 720 is the same configuration
    // with less room on both axes and the null row keeps 900 px of height.
    [AvaloniaTheory]
    [InlineData(1280d, 720d)]
    [InlineData(null, 900d)]
    public void EveryMode_StaysInsideTheLayout_WithAtMostOneVerticalBarPerRegion(double? width, double height)
    {
        // Red if any mode's content outside a scroll viewer runs past the layout's right or bottom
        // edge, or a region of stage 2 shows a second vertical scroll bar.
        using var mounted = Mount(width, height, realNight: true, get: _ => WithNightFilters(filters: 7, lengths: 20));
        var view = mounted.View;

        foreach (var mode in Enum.GetValues<TargetPageMode>())
        {
            view.Mode = mode;
            mounted.Settle();
            Assert.True(Overflow(view) <= 0.5, $"{mode} runs {Overflow(view)} past the layout's {view.Bounds.Height}");
            Assert.True(RightOverflow(view) <= 0.5, $"{mode} runs {RightOverflow(view)} past the layout's {view.Bounds.Width}");
            foreach (var region in new[] { "LeftColumn", "LanesRegion", "FramesRegion", "CompareTableHost", "IntegrationScroll" })
            {
                var bars = VerticalBars(view.Named<Control>(region));
                Assert.True(bars <= 1, $"{region} in {mode} shows {bars} vertical scroll bars");
            }

            // The chart's template is realized only once Compare nights has been shown.
            if (LanesScrollOrNull(view) is { } lanes)
            {
                Assert.True(VerticalBars(lanes) <= 1, $"LanesScroll in {mode} shows {VerticalBars(lanes)} vertical scroll bars");
            }
        }
    }

    // No 1600 x 900 row: see the note above EveryMode_StaysInsideTheLayout_WithAtMostOneVerticalBarPerRegion.
    [AvaloniaTheory]
    [InlineData(1280d, 720d, 2)]
    [InlineData(1280d, 720d, 12)]
    [InlineData(null, 900d, 12)]
    public void CompareNights_TheLanesScrollInTheirOwnRegion_AndTheTableBelowTakesAtMostFortyPercent(double? width, double height, int filters)
    {
        // Red if the switch is not above both, the lanes are not their own scrolling region,
        // the table is not below them in its host, takes more than 40 percent of the region or does
        // not scroll inside itself past that, a lane is under 96 px, or fewer than two lanes show.
        using var mounted = Mount(width, height, get: _ => WithNightFilters(filters));
        var view = mounted.View;
        view.Mode = TargetPageMode.CompareNights;
        mounted.Settle();
        var region = view.Named<Control>("CompareNightsRegion");
        var lanes = LanesScrollOrNull(view)!;
        var host = view.Named<Control>("CompareTableHost");
        var table = view.Named<CompareTablePart>("CompareTablePart");
        var part = view.Named<TrendChartPart>("TrendChartPart");

        Assert.Same(lanes, LaneCharts(view)[0].FindAncestorOfType<ScrollViewer>());
        Assert.DoesNotContain(lanes, part.Named<Control>("TrendHelp").GetVisualAncestors());
        Assert.DoesNotContain(lanes, part.Named<Control>("PillRow").GetVisualAncestors());
        Assert.Contains(host, table.GetVisualAncestors());
        Assert.True(LayoutParityCensusTests.IsShown(table), "the Compare table is not on screen");
        var switchBox = BoundsIn(view.Named<Control>("CheckedSwitch"), region);
        var lanesBox = BoundsIn(lanes, region);
        var tableBox = BoundsIn(host, region);
        output.WriteLine($"{width} x {height}, {filters} filters: region {region.Bounds}, lanes {lanesBox}, table {tableBox}");
        Assert.True(switchBox.Bottom <= lanesBox.Top + 0.5, $"the switch ends at {switchBox.Bottom}, the lanes start at {lanesBox.Top}");
        Assert.True(lanesBox.Bottom <= tableBox.Top + 0.5, $"the lanes end at {lanesBox.Bottom}, the table starts at {tableBox.Top}");
        Assert.True(tableBox.Height <= (0.4 * region.Bounds.Height) + 0.5, $"the table is {tableBox.Height} of a {region.Bounds.Height} region");
        if (filters > 2)
        {
            Assert.True(tableBox.Height >= (0.4 * region.Bounds.Height) - 1, $"a long table is {tableBox.Height} of a {region.Bounds.Height} region");
            Assert.Equal(1, VerticalBars(host));
        }

        var charts = LaneCharts(view);
        Assert.True(charts.Count >= 2, $"{charts.Count} lanes");
        Assert.All(charts, chart => Assert.True(chart.Bounds.Height >= 96d - 0.5, $"a lane is {chart.Bounds.Height} tall"));
        // A lane counts when nine tenths of it are in the viewport: at 1280 x 720 with the table at
        // its cap the second lane ends 1 px past a 281 px viewport.
        var visible = charts.Count(chart => BoundsIn(chart, lanes) is var box
            && Math.Min(box.Bottom, lanes.Bounds.Height) - Math.Max(box.Top, 0d) >= 0.9 * box.Height);
        Assert.True(visible >= 2, $"{visible} lanes in view in a {lanes.Bounds.Height} lanes region");
    }

    [AvaloniaTheory]
    [InlineData(1280d, 720d)]
    [InlineData(1600d, 900d)]
    public void Integration_IsOneScrollViewer_HoldingTheFullBarsThenTheTables(double width, double height)
    {
        // Red if the bars are not in their full form, the tables are not below them in
        // the same scroll viewer, or the hours table at the end cannot be reached by its one bar.
        using var mounted = Mount(width, height, get: _ => WithNightFilters(lengths: 20));
        var view = mounted.View;
        view.Mode = TargetPageMode.Integration;
        mounted.Settle();
        var scroll = view.Named<ScrollViewer>("IntegrationScroll");
        var bars = view.Named<IntegrationBarsPart>("IntegrationBarsPart");
        var tables = view.Named<IntegrationTablesPart>("IntegrationTablesPart");

        Assert.True(bars.IsFull);
        Assert.Same(scroll, bars.FindAncestorOfType<ScrollViewer>());
        Assert.Same(scroll, tables.FindAncestorOfType<ScrollViewer>());
        Assert.True(BoundsIn(bars, scroll).Bottom <= BoundsIn(tables, scroll).Top + 0.5, "the tables are not below the bars");
        Assert.True(LayoutParityCensusTests.IsShown(tables), "the Integration tables are not on screen");
        Assert.Equal(1, VerticalBars(view.Named<Control>("IntegrationRegion")));

        var overall = tables.Named<Control>("OverallTable");
        Assert.True(BoundsIn(overall, scroll).Top < scroll.Bounds.Height, "the Overall metrics table starts below the viewport at rest");
        scroll.Offset = new Vector(0, scroll.Extent.Height);
        mounted.Settle();
        var hours = BoundsIn(tables.Named<Control>("HoursTable"), scroll);
        Assert.True(hours.Top >= -0.5 && hours.Bottom <= scroll.Bounds.Height + 0.5, $"the hours table spans {hours.Top} to {hours.Bottom} in a {scroll.Bounds.Height} viewport at the end");
    }

    [AvaloniaFact]
    public void NightReview_WithNothingStored_TheLanesCapIsTheFloor_AndFollowsTheTextSize()
    {
        // Red if the lanes' cap with nothing stored, on a window with room, is other than the floor
        // (the night lane at 180 under the sections, the frames taking the rest), or keeps the floor
        // it took before a larger text size grew the lanes above the lane's card.
        using var mounted = Mount(null, 1400, realNight: true);
        var view = mounted.View;

        double AssertTheCap()
        {
            var cap = view.Named<ScrollViewer>("LanesRegion").MaxHeight;
            var chart = view.Named<Control>("LaneCard").Bounds.Height;
            output.WriteLine($"font {view.FontSize}: floor {view.LanesFloor}, cap {cap}, chart {chart}");
            Assert.Equal(view.LanesFloor, cap, 1d);
            Assert.Equal(ModesLayoutView.ChartHeightDefault, chart, 1d);
            return cap;
        }

        var before = AssertTheCap();
        mounted.Window.FontSize = 26;
        mounted.Settle();
        var after = AssertTheCap();
        Assert.True(after > before + 1d, $"the cap is {after} at the larger text size, {before} before, so the case cannot tell a stale floor");
    }

    // No 1600 x 900 row: see the note above EveryMode_StaysInsideTheLayout_WithAtMostOneVerticalBarPerRegion.
    [AvaloniaTheory]
    [InlineData(1280d, 720d)]
    [InlineData(null, 900d)]
    public void TheStageTwoViewers_HoldNothingWiderThanTheirViewport(double? width, double height)
    {
        // Red if content under a viewer with no sideways bar is wider than the viewer and
        // so cut at its right edge, which the edge check above does not see.
        using var mounted = Mount(width, height, realNight: true, get: _ => WithNightFilters(filters: 7, lengths: 20));
        var view = mounted.View;
        foreach (var (mode, viewers) in new[]
        {
            (TargetPageMode.CompareNights, new[] { "LanesScroll", "CompareScroll" }),
            (TargetPageMode.Integration, new[] { "IntegrationScroll" }),
        })
        {
            view.Mode = mode;
            mounted.Settle();
            foreach (var name in viewers)
            {
                var viewer = name == "LanesScroll" ? LanesScrollOrNull(view)! : view.Named<ScrollViewer>(name);
                Assert.True(viewer.Extent.Width <= viewer.Viewport.Width + 0.5,
                    $"{name} holds {viewer.Extent.Width} in a {viewer.Viewport.Width} viewport");
                // The extent is clamped to the viewport when the sideways bar is disabled, so the
                // content's own right edges are read too.
                var widest = ((Control)viewer.Content!).GetVisualDescendants().OfType<Control>().Prepend((Control)viewer.Content!)
                    .Where(child => child.IsEffectivelyVisible && child.Bounds.Width > 0
                        && !child.GetVisualAncestors().TakeWhile(a => !ReferenceEquals(a, viewer)).OfType<ScrollViewer>().Any())
                    .Max(child => child.TranslatePoint(new Point(child.Bounds.Width, 0), viewer)!.Value.X);
                Assert.True(widest <= viewer.Viewport.Width + 0.5, $"{name} draws content to {widest} in a {viewer.Viewport.Width} viewport");
            }
        }
    }

    // ---- Phase 24 R1 and R2: the sidebar and the moved sections ----------------------------

    private static TargetPageSettings StoredModes(string layoutJson)
        => JsonSerializer.Deserialize<DisplaySettings>("{\"target_page\":{\"layouts\":{\"modes\":" + layoutJson + "}}}")!.TargetPage;

    // The document after every queued write, replayed over the seeded one, as JSON.
    private static string Replayed(Mounted mounted, TargetPageSettings? seed = null)
        => JsonSerializer.Serialize(mounted.DisplayWrites
            .Aggregate(new DisplaySettings { TargetPage = seed ?? new TargetPageSettings() }, (document, write) => write(document)).TargetPage);

    private static bool IsCollapsed(NightsLedgerPart ledger) => ledger.Classes.Contains(":collapsed");

    // The at-rest pins describe the lanes with the Session metrics section closed: open, the section
    // scrolls above the timeline rather than taking frame rows (R2).
    private static void CloseNightMetrics(Mounted mounted)
    {
        mounted.View.Named<Expander>("NightMetricsSection").IsExpanded = false;
        mounted.Settle();
    }

    private static void DragSidebar(Mounted mounted, double dx)
    {
        var handle = mounted.View.Named<Control>("SidebarHandle");
        var from = handle.TranslatePoint(new Point(handle.Bounds.Width / 2d, handle.Bounds.Height / 2d), mounted.Window)!.Value;
        TargetPartHost.Press(mounted.Window, from);
        mounted.Window.MouseMove(from + new Point(dx / 2d, 0));
        mounted.Window.MouseMove(from + new Point(dx, 0));
        Dispatcher.UIThread.RunJobs();
        mounted.Window.MouseUp(from + new Point(dx, 0), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        mounted.Settle();
    }

    // The modes record after every queued write, replayed over the seed.
    private static TargetLayoutState StoredLayout(Mounted mounted, TargetPageSettings? seed = null)
        => JsonSerializer.Deserialize<TargetPageSettings>(Replayed(mounted, seed))!.Layouts["modes"];

    private static double Stop(NightsLedgerPart ledger) => ledger.CollapsedWidth + TableMetrics.ScrollBarSize;

    private static double Open(NightsLedgerPart ledger) => ledger.OpenWidth + TableMetrics.ScrollBarSize;

    private static double Narrow(NightsLedgerPart ledger) => ledger.NarrowWidth + TableMetrics.ScrollBarSize;

    [AvaloniaFact]
    public void Sidebar_WithNothingStored_IsFullyOpen_AndShowsEveryCustomColumn()
    {
        // Spec.md, Nights list: fully open shows every custom column. Red against a column that is
        // narrower than the table, or a heading drawn past the visible edge.
        using var mounted = MountWithTwoColumns();
        var ledger = mounted.View.Named<NightsLedgerPart>("NightsLedgerPart");
        var column = mounted.View.Named<ScrollViewer>("LeftColumn");

        Assert.False(IsCollapsed(ledger));
        Assert.Equal(Open(ledger), column.Bounds.Width, 0.5);
        var headings = ledger.Named<ItemsControl>("LedgerCustomHead").GetRealizedContainers().ToList();
        Assert.Equal(2, headings.Count);
        foreach (var heading in headings)
        {
            var right = heading.TranslatePoint(new Point(heading.Bounds.Width, 0), column)!.Value.X;
            Assert.True(right <= column.Viewport.Width + 0.5, $"a heading ends at {right} in a {column.Viewport.Width} viewport");
        }

        Assert.Empty(mounted.DisplayWrites);
    }

    [AvaloniaFact]
    public void Sidebar_ADragLeft_SlidesThePaneOverTheList_WithoutReflow()
    {
        // Spec.md, Nights list: the pane slides over the static list. Red against a list that
        // shrinks or reflows with the column.
        using var mounted = MountWithTwoColumns();
        var ledger = mounted.View.Named<NightsLedgerPart>("NightsLedgerPart");
        var column = mounted.View.Named<Control>("LeftColumn");
        var right = mounted.View.Named<Control>("RightRegion");
        var row = TargetPartHost.LedgerRowAt(ledger, 0);
        var strip = row.Children.OfType<ItemsControl>().Single();
        var rowWidth = row.Bounds.Width;
        var stripX = strip.TranslatePoint(default, ledger)!.Value.X;
        var width = column.Bounds.Width;
        var rightX = right.Bounds.X;

        DragSidebar(mounted, -40);

        Assert.Equal(rowWidth, row.Bounds.Width, 0.5);
        Assert.Equal(stripX, strip.TranslatePoint(default, ledger)!.Value.X, 0.5);
        Assert.Equal(width - 40, column.Bounds.Width, 1.5);
        Assert.Equal(rightX - 40, right.Bounds.X, 1.5);
        Assert.False(IsCollapsed(ledger));
        Assert.Equal(column.Bounds.Width, StoredLayout(mounted).SidebarWidth!.Value, 1.5);
    }

    [AvaloniaFact]
    public void Sidebar_ADragPastTheNarrowestOpenForm_IsTheRail_AndStoresCollapsed()
    {
        // The stop is the rail, and the rail is the collapsed state: the chevron over one button
        // per night. Red if a drag passes the stop, the open width is lost, the rail draws past
        // the column, or any of the open list's chrome is still drawn in it.
        var seed = StoredModes("{\"sidebar_width\":300}");
        using var mounted = MountWithColumns(1900, 900, seed, inShell: false, CustomColumnType.Text, CustomColumnType.Text);
        var ledger = mounted.View.Named<NightsLedgerPart>("NightsLedgerPart");
        var column = mounted.View.Named<ScrollViewer>("LeftColumn");
        Assert.Equal(300d, column.Bounds.Width, 0.5);

        DragSidebar(mounted, -1000);

        Assert.Equal(Stop(ledger), column.Bounds.Width, 1d);
        Assert.Equal(NightsLedgerPart.RailWidth + TableMetrics.ScrollBarSize, column.Bounds.Width, 1d);
        Assert.True(IsCollapsed(ledger));
        var stored = StoredLayout(mounted, seed);
        Assert.True(stored.SidebarCollapsed);
        Assert.Equal(300d, stored.SidebarWidth);

        var chevron = ledger.Named<Button>("CollapseChevron");
        var rail = ledger.Named<ItemsControl>("RailNights");
        var nights = rail.GetRealizedContainers().Select(container => container.GetVisualDescendants().OfType<Button>().Single()).ToList();
        Assert.Equal(mounted.Page.Sessions.Count, nights.Count);
        foreach (var drawn in nights.Prepend(chevron))
        {
            Assert.True(drawn.IsEffectivelyVisible);
            var left = drawn.TranslatePoint(default, column)!.Value.X;
            Assert.True(left >= -0.5 && left + drawn.Bounds.Width <= column.Viewport.Width + 0.5,
                $"a rail item spans {left} to {left + drawn.Bounds.Width} in a {column.Viewport.Width} viewport");
        }

        Assert.True(chevron.TranslatePoint(default, column)!.Value.Y + chevron.Bounds.Height
            <= nights[0].TranslatePoint(default, column)!.Value.Y + 0.5, "the chevron is not over the night buttons");
        Assert.False(ledger.Named<Button>("ExportButton").IsEffectivelyVisible);
        Assert.False(ledger.Named<Control>("LedgerSortNote").IsEffectivelyVisible);
        Assert.False(ledger.Named<TextBlock>("LedgerTitleText").IsEffectivelyVisible);
        Assert.False(ledger.Named<ListBox>("NightsLedger").IsEffectivelyVisible);

        DragSidebar(mounted, -100);
        Assert.True(IsCollapsed(ledger));
        Assert.Equal(Stop(ledger), column.Bounds.Width, 1d);
    }

    [AvaloniaFact]
    public void Sidebar_ADragJustUnderTheNarrowestOpenForm_StopsThere_WithTheTitleLineWhole()
    {
        // Ruling R8: the open list is never narrower than its title line or its fixed columns, so
        // the line is one line at every open width. Red against a title drawn under the actions,
        // a frame count covered by the pane, or a stored width that is not the width drawn.
        using var mounted = MountWithTwoColumns();
        var ledger = mounted.View.Named<NightsLedgerPart>("NightsLedgerPart");
        var column = mounted.View.Named<ScrollViewer>("LeftColumn");
        Assert.True(Open(ledger) > Narrow(ledger) + 1d, "the custom columns add no travel, so this case cannot fail");

        DragSidebar(mounted, Narrow(ledger) - 30d - column.Bounds.Width);

        Assert.Equal(Narrow(ledger), column.Bounds.Width, 1.5);
        Assert.False(IsCollapsed(ledger));
        Assert.Equal(Narrow(ledger), StoredLayout(mounted).SidebarWidth!.Value, 1.5);
        var title = ledger.Named<StackPanel>("LedgerTitle");
        var actions = ledger.Named<StackPanel>("LedgerActions");
        Assert.True(title.IsEffectivelyVisible && actions.IsEffectivelyVisible);
        Assert.True(title.Bounds.Right <= actions.Bounds.Left + 0.5,
            $"the title ends at {title.Bounds.Right} and the actions start at {actions.Bounds.Left}");
        Assert.Equal(title.Bounds.Center.Y, actions.Bounds.Center.Y, 1.5);
        var actionsRight = actions.TranslatePoint(new Point(actions.Bounds.Width, 0), column)!.Value.X;
        Assert.True(actionsRight <= column.Viewport.Width + 0.5, $"the actions end at {actionsRight} in a {column.Viewport.Width} viewport");

        var frames = TargetPartHost.LedgerRowAt(ledger, 0).Children.OfType<TextBlock>().Single(cell => TableRow.GetCol(cell) == "frames");
        var framesRight = frames.TranslatePoint(new Point(frames.Bounds.Width, 0), column)!.Value.X;
        Assert.True(framesRight <= column.Viewport.Width + 0.5, $"the frame count ends at {framesRight} in a {column.Viewport.Width} viewport");
        var custom = ledger.Named<ItemsControl>("LedgerCustomHead").GetRealizedContainers().Last();
        Assert.True(
            custom.TranslatePoint(new Point(custom.Bounds.Width, 0), column)!.Value.X > column.Viewport.Width,
            "the last custom column is not covered, so the list is not at its narrowest open form");
    }

    [AvaloniaFact]
    public void Sidebar_ARailButton_OpensItsNight_AndIsTheOneInTheAccent()
    {
        // The rail is a navigator: one button per night reading the day of the month, the whole
        // date in its tip, the open night selected. Red if a press does not move the open night,
        // two buttons are lit, or the press opens the list.
        using var mounted = Mount(1900, 900, stored: StoredModes("{\"sidebar_collapsed\":true}"));
        var ledger = mounted.View.Named<NightsLedgerPart>("NightsLedgerPart");
        var page = mounted.Page;
        Assert.True(page.Sessions.Count > 1, "one night cannot show a move");
        var nights = ledger.Named<ItemsControl>("RailNights").GetRealizedContainers()
            .Select(container => container.GetVisualDescendants().OfType<Button>().Single()).ToList();

        for (var index = 0; index < nights.Count; index++)
        {
            Assert.Equal(page.Sessions[index].SessionDate.ToString("dd", System.Globalization.CultureInfo.InvariantCulture), ContentText(nights[index]));
            Assert.Equal(page.Sessions[index].SessionDateText, ToolTip.GetTip(nights[index]));
        }

        Assert.Equal([true, .. Enumerable.Repeat(false, nights.Count - 1)], nights.Select(night => night.Classes.Contains("selected")));

        TargetPartHost.Click(mounted.Window, nights[1]);
        mounted.Settle();

        Assert.Same(page.Sessions[1], page.SelectedSession);
        Assert.Equal([false, true, .. Enumerable.Repeat(false, nights.Count - 2)], nights.Select(night => night.Classes.Contains("selected")));
        Assert.True(IsCollapsed(ledger));
        Assert.Empty(mounted.DisplayWrites);
    }

    private static string? ContentText(Button button)
        => button.GetVisualDescendants().OfType<TextBlock>().Single().Text;

    [AvaloniaFact]
    public void Sidebar_TheGlyphJumpsToTheStop_AndRestoresTheLastWidth()
    {
        // Spec.md, Nights list: the collapse glyph jumps straight to the stop. Red if it takes
        // another width, expanding comes back elsewhere, or either key is not written.
        var seed = StoredModes("{\"sidebar_width\":300}");
        using var mounted = MountWithColumns(1900, 900, seed, inShell: false, CustomColumnType.Text, CustomColumnType.Text);
        var ledger = mounted.View.Named<NightsLedgerPart>("NightsLedgerPart");
        var column = mounted.View.Named<Control>("LeftColumn");
        var chevron = ledger.Named<Button>("CollapseChevron");

        TargetPartHost.Click(mounted.Window, chevron);
        mounted.Settle();
        Assert.True(IsCollapsed(ledger), "the chevron did not collapse");
        Assert.Equal(Stop(ledger), column.Bounds.Width, 1d);
        Assert.True(StoredLayout(mounted, seed).SidebarCollapsed);

        TargetPartHost.Click(mounted.Window, chevron);
        mounted.Settle();
        Assert.False(IsCollapsed(ledger), "the chevron did not expand");
        Assert.Equal(300d, column.Bounds.Width, 0.5);
        var stored = StoredLayout(mounted, seed);
        Assert.False(stored.SidebarCollapsed);
        Assert.Equal(300d, stored.SidebarWidth);
    }

    [AvaloniaFact]
    public void Sidebar_WithNoCustomColumn_OpensToTheTitleLine_EvenFromAStoredCollapse()
    {
        // Ruling R8: with no custom column the table is a box and a date, and open is the title
        // line's width. Red against a list mounted collapsed that never measures its open title
        // line, and so has no travel to open into.
        using var mounted = Mount(1900, 900, stored: StoredModes("{\"sidebar_collapsed\":true}"));
        var ledger = mounted.View.Named<NightsLedgerPart>("NightsLedgerPart");
        var column = mounted.View.Named<Control>("LeftColumn");
        Assert.True(IsCollapsed(ledger));
        Assert.Equal(Stop(ledger), column.Bounds.Width, 1d);

        TargetPartHost.Click(mounted.Window, ledger.Named<Button>("CollapseChevron"));
        mounted.Settle();

        Assert.False(IsCollapsed(ledger));
        Assert.True(Open(ledger) > Stop(ledger) + 1, $"open {Open(ledger)} is no wider than the stop {Stop(ledger)}");
        Assert.Equal(Open(ledger), column.Bounds.Width, 1d);
    }

    [AvaloniaFact]
    public void Sidebar_ADragPastOpen_StoresFullyOpen()
    {
        // Red if the column grows past the table, or a drag to open stores a figure that would not
        // follow a custom column added later.
        var seed = StoredModes("{\"sidebar_width\":300}");
        using var mounted = MountWithColumns(1900, 900, seed, inShell: false, CustomColumnType.Text, CustomColumnType.Text);
        var ledger = mounted.View.Named<NightsLedgerPart>("NightsLedgerPart");
        var column = mounted.View.Named<Control>("LeftColumn");

        DragSidebar(mounted, 500);

        Assert.Equal(Open(ledger), column.Bounds.Width, 1d);
        var stored = StoredLayout(mounted, seed);
        Assert.Null(stored.SidebarWidth);
        Assert.False(stored.SidebarCollapsed);
    }

    [AvaloniaTheory]
    [InlineData(50d)]
    [InlineData(9999d)]
    [InlineData(300d)]
    public void Sidebar_StoredWidthsAreClamped(double width)
    {
        // Ruling R10: a width stored by the old forms clamps without a migration and writes nothing.
        // An open width clamps to the open travel and never to the rail, or the chevron would have
        // nothing to collapse.
        using var mounted = MountWithColumns(
            1900, 900, StoredModes("{\"sidebar_width\":" + width + "}"), inShell: false, CustomColumnType.Text, CustomColumnType.Text);
        var ledger = mounted.View.Named<NightsLedgerPart>("NightsLedgerPart");
        var column = mounted.View.Named<Control>("LeftColumn");

        Assert.Equal(Math.Clamp(width, Narrow(ledger), Open(ledger)), column.Bounds.Width, 1d);
        Assert.False(IsCollapsed(ledger));
        Assert.Empty(mounted.DisplayWrites);
    }

    [AvaloniaFact]
    public void Sidebar_KeysStep24InsideTheTravel_AndWriteOnRelease()
    {
        // Red if a key step is not 24, or the width is written before the key is released.
        using var mounted = MountWithTwoColumns();
        var ledger = mounted.View.Named<NightsLedgerPart>("NightsLedgerPart");
        var column = mounted.View.Named<Control>("LeftColumn");
        var handle = mounted.View.Named<Control>("SidebarHandle");
        var start = column.Bounds.Width;

        handle.Focus();
        mounted.Window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(start - 24d, column.Bounds.Width, 1.5);
        Assert.Empty(mounted.DisplayWrites);
        mounted.Window.KeyReleaseQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(mounted.DisplayWrites);
        Assert.Equal(start - 24d, StoredLayout(mounted).SidebarWidth!.Value, 1.5);

        mounted.Window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        mounted.Window.KeyReleaseQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(start, column.Bounds.Width, 1.5);
        Assert.False(IsCollapsed(ledger));
    }

    [AvaloniaFact]
    public void Sidebar_KeysTakeTheNarrowestOpenFormToTheRailAndBack_InOneStepEach()
    {
        // No width between the rail and the narrowest open form is drawn, so a key crosses them in
        // one press. Red against a handle that steps 24 into the gap and is put straight back.
        using var mounted = MountWithTwoColumns();
        var ledger = mounted.View.Named<NightsLedgerPart>("NightsLedgerPart");
        var column = mounted.View.Named<Control>("LeftColumn");
        var handle = mounted.View.Named<Control>("SidebarHandle");
        DragSidebar(mounted, Narrow(ledger) - 30d - column.Bounds.Width);
        Assert.Equal(Narrow(ledger), column.Bounds.Width, 1.5);

        handle.Focus();
        mounted.Window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        mounted.Window.KeyReleaseQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        mounted.Settle();
        Assert.True(IsCollapsed(ledger));
        Assert.Equal(Stop(ledger), column.Bounds.Width, 1d);
        Assert.True(StoredLayout(mounted).SidebarCollapsed);

        mounted.Window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        mounted.Window.KeyReleaseQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        mounted.Settle();
        Assert.False(IsCollapsed(ledger));
        Assert.Equal(Narrow(ledger), column.Bounds.Width, 1.5);
        Assert.False(StoredLayout(mounted).SidebarCollapsed);
    }

    [AvaloniaFact]
    public void Sidebar_ManyCustomColumns_LeaveTheRightRegionItsFloor()
    {
        // Ruling R7: extra custom columns stay covered rather than squeezing the night pane.
        using var mounted = MountWithColumns(
            1280, 800, null, inShell: true, [.. Enumerable.Repeat(CustomColumnType.Text, 8)]);
        var ledger = mounted.View.Named<NightsLedgerPart>("NightsLedgerPart");
        var column = mounted.View.Named<ScrollViewer>("LeftColumn");
        var right = mounted.View.Named<Control>("RightRegion");
        var grid = mounted.View.Named<Control>("ReviewGrid");

        Assert.True(right.Bounds.Width >= ModesLayoutView.FramesFloor - 0.5, $"the right region is {right.Bounds.Width}");
        Assert.Equal(grid.Bounds.Width - SidebarHandle.Thickness - ModesLayoutView.FramesFloor, column.Bounds.Width, 1d);
        var last = ledger.Named<ItemsControl>("LedgerCustomHead").GetRealizedContainers().Last();
        Assert.True(
            last.TranslatePoint(default, column)!.Value.X > column.Viewport.Width,
            "the last custom column is not covered, so this case cannot fail");
    }

    [AvaloniaFact]
    public void Frames_AreCompactFromTheRightRegionsWidth_NotTheWindows()
    {
        // Red if the compact frames follow the window rather than the right region: the same
        // sidebar leaves under the 800 the wide form needs at 1100 and more at 1900.
        using (var narrow = Mount(1100, 900, realNight: true))
        {
            var right = narrow.View.Named<Control>("RightRegion");
            Assert.True(right.Bounds.Width < FramesColumn.WideWidth, $"the right region is {right.Bounds.Width}");
            Assert.True(narrow.View.Named<FramesPart>("FramesPart").IsCompact, "the frames keep the wide chrome in a narrow right region");
        }

        using var wide = Mount(1900, 900, realNight: true);
        Assert.False(wide.View.Named<FramesPart>("FramesPart").IsCompact, "the frames stay compact in a wide right region");
    }

    [AvaloniaFact]
    public void TheFramesRegion_IsTheFramesPartAtTheRightColumnsFullWidth()
    {
        // P24 R22: red if a findings column is back beside the frames table, or the frames part
        // is narrower than its region.
        using var mounted = Mount(realNight: true);
        var view = mounted.View;
        Assert.Null(view.NamedOrNull<Control>("FindingsPart"));
        var region = view.Named<Control>("FramesRegion");
        var frames = view.Named<FramesPart>("FramesPart");
        Assert.True(region.Bounds.Width > ModesLayoutView.FramesFloor, $"the frames region is {region.Bounds.Width} wide");
        Assert.Equal(region.Bounds.Width, frames.Bounds.Width, 0.5);
        Assert.Equal(region.Bounds.Height, frames.Bounds.Height, 0.5);
    }

    [AvaloniaFact]
    public void NightMetrics_IsOpenByDefaultHoldingTheFourParts_AndStores()
    {
        // Red if the section's default is wrong, a part is left in the sidebar or the lit row,
        // the lanes are out of order, or a toggle is not written.
        using var mounted = Mount(1900, 900);
        var view = mounted.View;
        var lanes = view.Named<ScrollViewer>("LanesRegion");
        var metrics = view.Named<Expander>("NightMetricsSection");
        var ledger = view.Named<NightsLedgerPart>("NightsLedgerPart");

        Assert.True(metrics.IsExpanded);
        Assert.Contains(lanes, metrics.GetVisualAncestors());
        foreach (var name in new[] { "PerFilterTablePart", "RangesTablePart", "ComparisonLine", "SharpestFramePart" })
        {
            var part = view.Named<Control>(name);
            Assert.Contains(metrics, part.GetVisualAncestors());
            Assert.DoesNotContain(ledger, part.GetVisualAncestors());
            Assert.Same(mounted.Harness.ViewModel.SelectedSession, part.DataContext);
        }

        var header = BoundsIn(view.Named<NightHeaderPart>("NightHeaderPart"), lanes);
        var section = BoundsIn(metrics, lanes);
        var timeline = BoundsIn(view.Named<NightTimelinePart>("NightTimelinePart"), lanes);
        var chart = BoundsIn(view.Named<NightMetricsPart>("NightMetricsPart"), lanes);
        output.WriteLine($"header {header}, section {section}, header line {((NightMetricsSection)metrics).HeaderHeight}, timeline {timeline}, chart {chart}, lanes {lanes.Bounds.Height}, floor {view.LanesFloor}");
        Assert.True(header.Bottom <= section.Top + 0.5 && section.Bottom <= chart.Top + 0.5, $"header {header}, metrics {section}, chart {chart}");
        Assert.True(chart.Bottom <= timeline.Top + 0.5, $"chart {chart}, timeline {timeline}");
        Assert.Empty(mounted.Harness.DisplayWrites);

        metrics.IsExpanded = false;
        mounted.Settle();
        Assert.Contains("\"night_metrics_open\":false", Replayed(mounted), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void NightMetrics_OpensAsStored_WithoutAWrite()
    {
        // Red if a stored state is not applied, or applying it queues a write.
        var seed = StoredModes("{\"night_metrics_open\":false,\"notes_open\":true}");
        using var mounted = Mount(1900, 900, stored: seed);
        var metrics = mounted.View.Named<Expander>("NightMetricsSection");
        Assert.False(metrics.IsExpanded);
        Assert.Empty(mounted.Harness.DisplayWrites);
    }

    // ---- The night lane's fold: the chevron in the card's header line. ----

    private static ToggleButton LaneToggle(ModesLayoutView view)
        => view.Named<NightMetricsPart>("NightMetricsPart").GetVisualDescendants().OfType<ToggleButton>().Single(button => button.Name == "LaneToggle");

    [AvaloniaTheory]
    [InlineData(1280d, 720d)]
    [InlineData(1280d, 600d)]
    public void TheLaneChevron_FoldsTheLaneToItsHeaderLine_GivesTheRowsTheRoom_AndStores(double width, double height)
    {
        // Red if the fold leaves the plot or the timeline drawn, takes the pills with them, gives
        // the frames less than the lane's height back, leaves a handle that can store a height
        // against the folded card, or is not written; or if unfolding does not restore the lane.
        using var mounted = Mount(width, height, realNight: true);
        CloseNightMetrics(mounted);
        var view = mounted.View;
        var card = view.Named<Border>("LaneCard");
        var part = view.Named<NightMetricsPart>("NightMetricsPart");
        var lanes = view.Named<ScrollViewer>("LanesRegion");
        var rows = view.Named<FramesPart>("FramesPart").Named<ListBox>("FrameRows");
        var row = rows.ContainerFromIndex(0)!.Bounds.Height;
        var open = card.Bounds.Height;
        var rowsOpen = rows.Bounds.Height;
        var writes = mounted.Harness.DisplayWrites.Count;
        Assert.True(part.IsOpen);
        Assert.True(LaneToggle(view).IsChecked);

        LaneToggle(view).IsChecked = false;
        mounted.Settle();

        var line = part.Named<Control>("Header").Bounds.Height;
        output.WriteLine($"{width} x {height}: lane {open} open, {card.Bounds.Height} folded over a line of {line}; rows {rowsOpen / row:0.##} open, {rows.Bounds.Height / row:0.##} folded");
        Assert.False(part.IsOpen);
        Assert.False(part.Named<Control>("PlotHost").IsEffectivelyVisible);
        Assert.False(view.Named<NightTimelinePart>("NightTimelinePart").IsEffectivelyVisible);
        Assert.True(part.Named<ToggleButton>("GuidingPill").IsEffectivelyVisible);
        Assert.True(LaneToggle(view).IsEffectivelyVisible);
        Assert.Equal(line + card.Padding.Top + card.Padding.Bottom + card.BorderThickness.Top + card.BorderThickness.Bottom, card.Bounds.Height, 0.5);
        Assert.True(card.Bounds.Height <= 32d, $"the folded lane is {card.Bounds.Height} tall");
        Assert.Equal(BoundsIn(card, lanes).Bottom, lanes.Bounds.Height, 1d);
        Assert.Equal(rowsOpen + (open - card.Bounds.Height), rows.Bounds.Height, 1.5d);
        Assert.True(rows.Bounds.Height >= rowsOpen + (3 * row) - 0.5, $"the fold gave the table {rows.Bounds.Height - rowsOpen} px");
        Assert.False(view.Named<LanesHandle>("LanesHandle").IsEnabled);
        Assert.True(Overflow(view) <= 0.5, $"the layout's content runs {Overflow(view)} past its {view.Bounds.Height}");
        Assert.Equal(writes + 1, mounted.Harness.DisplayWrites.Count);
        Assert.Contains("\"lane_open\":false", Replayed(mounted), StringComparison.Ordinal);
        Assert.Null(mounted.Page.TargetPage.LanesHeight("modes"));

        LaneToggle(view).IsChecked = true;
        mounted.Settle();

        Assert.True(part.IsOpen);
        Assert.Equal(open, card.Bounds.Height, 1d);
        Assert.Equal(rowsOpen, rows.Bounds.Height, 1.5d);
        Assert.True(part.Named<Control>("PlotHost").IsEffectivelyVisible);
        Assert.True(view.Named<NightTimelinePart>("NightTimelinePart").IsEffectivelyVisible);
        Assert.True(view.Named<LanesHandle>("LanesHandle").IsEnabled);
        Assert.Contains("\"lane_open\":true", Replayed(mounted), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void TheLane_OpensAsStored_WithoutAWrite_AndIsOpenWithNothingStored()
    {
        // Red if a stored fold is not applied, applying it queues a write, or the lane is folded
        // for a user who has stored nothing.
        using (var fresh = Mount(1280, 720, realNight: true))
        {
            Assert.True(fresh.View.Named<NightMetricsPart>("NightMetricsPart").IsOpen);
            Assert.Empty(fresh.Harness.DisplayWrites);
        }

        var seed = StoredModes("{\"sidebar_width\":472,\"night_metrics_open\":false,\"lane_open\":false}");
        using var mounted = Mount(1280, 720, realNight: true, stored: seed);
        var view = mounted.View;

        Assert.False(view.Named<NightMetricsPart>("NightMetricsPart").IsOpen);
        Assert.False(LaneToggle(view).IsChecked);
        Assert.False(view.Named<NightTimelinePart>("NightTimelinePart").IsEffectivelyVisible);
        Assert.True(view.Named<Control>("LaneCard").Bounds.Height <= 32d, $"the stored fold left the lane {view.Named<Control>("LaneCard").Bounds.Height} tall");
        Assert.Empty(mounted.Harness.DisplayWrites);
    }

    [AvaloniaFact]
    public void AFoldedLane_WithTheMetricsSectionOpen_KeepsTheLanesCapped_AndScrollsThem()
    {
        // Red if folding the lane lifts the cap off the lanes, so the Session metrics section's
        // open body pushes the frames table down instead of scrolling (R2, R15).
        using var mounted = Mount(1280, 720, realNight: true);
        var view = mounted.View;
        var lanes = view.Named<ScrollViewer>("LanesRegion");
        Assert.True(view.Named<Expander>("NightMetricsSection").IsExpanded);

        LaneToggle(view).IsChecked = false;
        mounted.Settle();

        Assert.Equal(view.LanesFloor, lanes.Bounds.Height, 1d);
        Assert.True(lanes.Bounds.Height <= 100d, $"the lanes are {lanes.Bounds.Height} tall with the lane folded");
        Assert.True(lanes.Extent.Height > lanes.Viewport.Height + 20d, $"extent {lanes.Extent.Height}, viewport {lanes.Viewport.Height}");
        Assert.True(Overflow(view) <= 0.5, $"the layout's content runs {Overflow(view)} past its {view.Bounds.Height}");
    }

    [AvaloniaFact]
    public async Task ALaneFold_QueuesAWriteTheWriterCanRunOffTheUiThread()
    {
        // Red if the queued write reads the part inside the writer's thread (R19's shape).
        using var mounted = Mount(1900, 900, realNight: true);
        LaneToggle(mounted.View).IsChecked = false;
        mounted.Settle();
        var write = Assert.Single(mounted.Harness.DisplayWrites);

        var written = await Task.Run(() => write(new DisplaySettings()));

        Assert.False(written.TargetPage.Layouts["modes"].LaneOpen);
        Assert.Contains("\"lane_open\":false", JsonSerializer.Serialize(written.TargetPage.Layouts["modes"]), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void AtTheRightRegionsFloor_TheLaneHeaderIsOneLine_WithTheSeriesInAMenu()
    {
        // Red if, with the right region at its 682 pixel floor, the lane's pills wrap to a second
        // line, a header control runs past the card, or the series cannot be reached.
        using var mounted = Mount(1280, 720, realNight: true);
        var view = mounted.View;
        mounted.Window.Width -= view.Named<Control>("RightRegion").Bounds.Width - ModesLayoutView.FramesFloor;
        mounted.Settle();
        mounted.Settle();
        Assert.Equal(ModesLayoutView.FramesFloor, view.Named<Control>("RightRegion").Bounds.Width, 1d);
        CloseNightMetrics(mounted);

        var card = view.Named<Border>("LaneCard");
        var part = view.Named<NightMetricsPart>("NightMetricsPart");
        var chart = part.GetVisualDescendants().OfType<MetricChartView>().Single();
        var row = part.Named<WrapPanel>("PillRow");
        var pill = part.Named<ToggleButton>("GuidingPill");
        output.WriteLine($"row {row.Bounds}, pill {pill.Bounds}, series in menu {chart.SeriesInMenu}, scope in menu {chart.ScopeInMenu}");

        Assert.True(chart.SeriesInMenu);
        Assert.True(part.Named<Button>("MetricsMenu").IsEffectivelyVisible);
        Assert.Equal(pill.Bounds.Height, row.Bounds.Height, 0.5);
        Assert.Equal(row.Bounds.Height, part.Named<Control>("Header").Bounds.Height, 0.5);
        foreach (var control in part.Named<Control>("Header").GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible))
        {
            var box = BoundsIn(control, card);
            Assert.True(box.Left >= -0.5 && box.Right <= card.Bounds.Width + 0.5, $"{control.Name ?? control.GetType().Name} spans {box.Left} to {box.Right} in a card of {card.Bounds.Width}");
            Assert.True(box.Top >= -0.5 && box.Bottom <= BoundsIn(part.Named<Control>("Header"), card).Bottom + 0.5, $"{control.Name ?? control.GetType().Name} spans {box.Top} to {box.Bottom}, off the header line");
        }

        Assert.True(BoundsIn(LaneToggle(view), card).Right <= card.Bounds.Width + 0.5);
        Assert.True(BoundsIn(LaneToggle(view), card).Left >= BoundsIn(row, card).Right - 0.5, "the chevron is not at the line's end, past the pills");
    }

    [AvaloniaFact]
    public void NightHeader_HasNoNotesDisclosure()
    {
        // Red if the "Notes" button or the notes glyph is back at the top right of the night
        // header (R17): the Session notes section is the one disclosure.
        using var mounted = Mount(1900, 900);
        var header = mounted.View.Named<NightHeaderPart>("NightHeaderPart");
        Assert.Null(header.NamedOrNull<Control>("NotesToggle"));
        Assert.DoesNotContain(header.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == "Notes");
        Assert.DoesNotContain(header.GetVisualDescendants().OfType<HelpButton>(), glyph => glyph.Topic == "target.session-notes");
    }

    [AvaloniaFact]
    public void GuidingPart_IsNoLongerInTheLayout()
    {
        // Red if the separate guiding section is still placed under the chart (R3 moves guiding into the chart).
        using var mounted = Mount(1900, 900);
        Assert.Null(mounted.View.NamedOrNull<Control>("GuidingPart"));
        Assert.DoesNotContain(mounted.View.GetLogicalDescendants().OfType<Control>(), control => control.GetType().Name == "GuidingPart");
    }

    // ---- Phase 24 R19 and R20: the section writes off the UI thread, the lanes capped at their content ----

    [AvaloniaTheory]
    [InlineData("NightMetricsSection", "night_metrics_open", false)]
    public async Task ASectionToggle_QueuesAWriteTheWriterCanRunOffTheUiThread(string section, string key, bool toggled)
    {
        // Red if the queued write reads the section inside the writer's thread: "Call from invalid
        // thread" and the toggle never persists (R19).
        using var mounted = Mount(1900, 900);
        mounted.View.Named<Expander>(section).IsExpanded = toggled;
        mounted.Settle();
        var write = Assert.Single(mounted.Harness.DisplayWrites);

        var written = await Task.Run(() => write(new DisplaySettings()));

        var layout = JsonSerializer.Serialize(written.TargetPage.Layouts["modes"]);
        Assert.Contains($"\"{key}\":{(toggled ? "true" : "false")}", layout, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task AHandleKeyPress_QueuesAWriteTheWriterCanRunOffTheUiThread_AndGrowsTheChart()
    {
        // Red if the queued write reads a control inside the writer's thread: "Call from invalid
        // thread" and the height never persists (R19's shape); or the chart does not follow the
        // one handle's step (night pane round).
        using var mounted = Mount(1900, 900, stored: StoredModes("{\"night_metrics_open\":false}"));
        var lanes = mounted.View.Named<ScrollViewer>("LanesRegion").Bounds.Height;
        mounted.View.Named<LanesHandle>("LanesHandle").Focus();
        mounted.Window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        mounted.Window.KeyReleaseQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        mounted.Settle();
        var write = Assert.Single(mounted.Harness.DisplayWrites);

        var written = await Task.Run(() => write(new DisplaySettings()));

        var layout = written.TargetPage.Layouts["modes"];
        Assert.Equal(lanes + LanesHandle.KeyStep, layout.LanesHeight!.Value, 1d);
        Assert.Null(layout.ChartHeight);
        Assert.Equal(ModesLayoutView.ChartHeightDefault + LanesHandle.KeyStep, mounted.View.Named<Control>("LaneCard").Bounds.Height, 1d);
    }

    [AvaloniaFact]
    public void TheMetricsSectionClosed_TheChartEndsAtTheHandle_AndOpeningItScrollsTheLanes()
    {
        // Red if a stored lanes height leaves empty space between the chart and the handle (the
        // chart no longer fills the cap), or the section's open body moves the handle instead of
        // scrolling inside the lanes (R2, R15).
        var seed = StoredModes("{\"lanes_height\":600,\"night_metrics_open\":true}");
        using var mounted = Mount(1900, 1400, stored: seed);
        var view = mounted.View;
        var region = view.Named<Grid>("NightReviewRegion");
        var lanes = view.Named<ScrollViewer>("LanesRegion");
        var metrics = view.Named<Expander>("NightMetricsSection");
        var chart = view.Named<Control>("LaneCard");
        var frames = view.Named<Control>("FramesRegion");

        metrics.IsExpanded = false;
        mounted.Settle();
        output.WriteLine($"chart bottom {BoundsIn(chart, region).Bottom}, lanes {lanes.Bounds.Height}, frames top {BoundsIn(frames, region).Top}");
        Assert.Equal(600d, lanes.Bounds.Height, 1d);
        Assert.Equal(BoundsIn(chart, region).Bottom + LanesHandle.Thickness, BoundsIn(frames, region).Top, 1d);

        metrics.IsExpanded = true;
        mounted.Settle();
        Assert.Equal(600d, lanes.Bounds.Height, 1d);
        Assert.True(lanes.Extent.Height > lanes.Viewport.Height + 20d, $"extent {lanes.Extent.Height}, viewport {lanes.Viewport.Height} with the section open");
    }

    // The shell's history observes the page's Mode (.planning/mouse-navigation.md): a strip press
    // writes it, and Back across a mode switch writes it the other way, which the layout follows.
    [AvaloniaFact]
    public void ModeStrip_ReportsToThePage_AndFollowsThePage()
    {
        using var mounted = Mount();
        var view = mounted.View;
        var page = mounted.Page;

        // Attach never writes the page, or every open would push a second history entry.
        Assert.Null(page.Mode);

        view.SelectMode.Execute(TargetPageMode.Integration);
        mounted.Settle();
        Assert.Equal(nameof(TargetPageMode.Integration), page.Mode);
        Assert.True(view.Named<Control>("IntegrationRegion").IsVisible);

        page.Mode = nameof(TargetPageMode.CompareNights);
        mounted.Settle();
        Assert.Equal(TargetPageMode.CompareNights, view.Mode);
        Assert.True(view.Named<Control>("CompareNightsRegion").IsVisible);
        Assert.False(view.Named<Control>("IntegrationRegion").IsVisible);
    }
}
