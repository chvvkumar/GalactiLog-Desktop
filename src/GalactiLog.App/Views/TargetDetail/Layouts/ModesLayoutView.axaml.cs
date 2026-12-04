using Avalonia;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using GalactiLog.App.ViewModels.TargetDetail;
using GalactiLog.Core.Settings;

namespace GalactiLog.App.Views.TargetDetail.Layouts;

/// <summary>Layout C's three questions; the mode is the view's own and is never stored.</summary>
public enum TargetPageMode { NightReview, CompareNights, Integration }

/// <summary>Layout C, Question Modes (spec 6.1): the nights sidebar in every mode and the mode's
/// region beside it.</summary>
public partial class ModesLayoutView : TargetLayoutView
{
    public static readonly StyledProperty<TargetPageMode> ModeProperty =
        AvaloniaProperty.Register<ModesLayoutView, TargetPageMode>(nameof(Mode));

    private const string LayoutKey = "modes";

    /// <summary>The frames table's floor, the session pane's filter table minimum, and the right
    /// region's least width beside the sidebar.</summary>
    public const double FramesFloor = 682d;

    /// <summary>The Compare table's largest share of its region's height.</summary>
    public const double CompareTableShare = 0.4d;

    /// <summary>The night lane's height (the card: its header line, the plot and the timeline
    /// under it) with nothing stored on a window that leaves the frames their rows at rest, and
    /// what the handle's double click returns there.</summary>
    public const double ChartHeightDefault = 180d;

    /// <summary>The least the handle lets the night lane be, and what the lane comes down to with
    /// nothing stored on a window too short for it and the frames' rows at rest: the header line,
    /// the timeline and a plot of some 46 pixels, which still reads as a trend.</summary>
    public const double ChartFloor = 124d;

    /// <summary>The frame rows the table keeps with nothing stored before the night lane takes
    /// more than its floor: on a short window the lane gives its height back to the table.</summary>
    public const int FrameRowsAtRest = 6;

    public ModesLayoutView()
    {
        SelectMode = new RelayCommand<TargetPageMode>(mode =>
        {
            Mode = mode;
            ShowMode();
            // The shell's history observes the page's Mode, so a press is reported there; the
            // attach below never writes it, or every open would push a second entry.
            if (Page is { } page)
            {
                page.Mode = mode.ToString();
            }
        });
        InitializeComponent();
        NightReviewButton.Command = SelectMode;
        CompareNightsButton.Command = SelectMode;
        IntegrationButton.Command = SelectMode;

        UseSpine(LayoutKey, NightsLedgerPart, LanesRegion, LanesHandle, FramesRegion, FramesPart);
        SidebarHandle.Attach(LeftColumn, NightsLedgerPart, LayoutKey, () => Page?.TargetPage, SidebarRoom);
        NightsLedgerPart.CollapseToggle.Command = new RelayCommand(SidebarHandle.ToggleCollapsed);
        // The one handle sizes both: its cap on the lanes is applied as the lane card's height less
        // what sits above the card, so a drag trades chart height for frame rows directly.
        LanesRegion.PropertyChanged += (_, e) =>
        {
            if (e.Property == MaxHeightProperty)
            {
                FitChart();
            }
        };
        NightReviewRegion.SizeChanged += (_, _) => LanesHandle.Refresh();
        NightHeaderPart.SizeChanged += (_, _) => RefitLanes();
        NightMetricsSection.SizeChanged += (_, _) => RefitLanes();
        // Folded, the card is as tall as its header line, and the lanes' cap follows that line.
        LaneCard.SizeChanged += (_, _) =>
        {
            if (!NightMetricsPart.IsOpen)
            {
                LanesHandle.Refresh();
            }
        };
        CompareNightsRegion.SizeChanged += (_, e) => CompareTableHost.MaxHeight = Math.Floor(CompareTableShare * e.NewSize.Height);

        ReviewGrid.SizeChanged += (_, _) => SidebarHandle.Refresh();
        RightRegion.SizeChanged += (_, e) => ApplyForm(e.NewSize.Width);
        ApplyForm(double.PositiveInfinity);
        NightMetricsSection.PropertyChanged += (_, e) => OnSectionToggled(e, Expander.IsExpandedProperty, (state, open) => state with { NightMetricsOpen = open });
        NightMetricsPart.PropertyChanged += (_, e) =>
        {
            if (e.Property == Parts.NightMetricsPart.IsOpenProperty)
            {
                ShowLane();
            }

            OnSectionToggled(e, Parts.NightMetricsPart.IsOpenProperty, (state, open) => state with { LaneOpen = open });
        };
        ShowMode();
    }

    public TargetPageMode Mode
    {
        get => GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    public RelayCommand<TargetPageMode> SelectMode { get; }

    /// <summary>The lanes region's height with nothing stored on a window with room for it: down
    /// to the bottom of the night lane at its default height, or of its header line when it is
    /// folded, so the lane is whole at rest and the frame rows take the rest.</summary>
    public double LanesFloor => AboveTheLane + (NightMetricsPart.IsOpen ? ChartHeightDefault : LaneCard.Bounds.Height);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ModeProperty)
        {
            ShowMode();
        }
    }

    // A toggle button flips itself on a click, so all three are set from Mode after every press.
    private void ShowMode()
    {
        NightReviewRegion.IsVisible = Mode == TargetPageMode.NightReview;
        CompareNightsRegion.IsVisible = Mode == TargetPageMode.CompareNights;
        IntegrationRegion.IsVisible = Mode == TargetPageMode.Integration;
        NightReviewButton.IsChecked = Mode == TargetPageMode.NightReview;
        CompareNightsButton.IsChecked = Mode == TargetPageMode.CompareNights;
        IntegrationButton.IsChecked = Mode == TargetPageMode.Integration;
        if (Mode == TargetPageMode.CompareNights && DataContext is TargetDetailViewModel page)
        {
            page.TargetChart.ShowAllSessions = true;
        }
    }

    // The list never takes the right region under the frames table's floor; past that the pane
    // covers the rest (ruling R7).
    private double SidebarRoom()
        => ReviewGrid.Bounds.Width > 0d ? ReviewGrid.Bounds.Width - SidebarHandle.Thickness - FramesFloor : double.PositiveInfinity;

    // The frames fill the right column (P24 R22), so the shared width rule decides their form.
    private void ApplyForm(double rightWidth) => FramesColumn.Apply(FramesPart, rightWidth);

    // A section's disclosure is stored on change; applying the stored value leaves the record equal
    // and writes nothing. The value is read here, on the UI thread: the writer applies the change
    // again on its own thread, where a control read throws (R19).
    private void OnSectionToggled(AvaloniaPropertyChangedEventArgs e, AvaloniaProperty disclosure, Func<TargetLayoutState, bool, TargetLayoutState> change)
    {
        if (e.Property != disclosure)
        {
            return;
        }

        var open = e.GetNewValue<bool>();
        Page?.TargetPage.SetLayout(LayoutKey, state => change(state, open));
    }

    protected override void OnPageAttached(TargetDetailViewModel page)
    {
        var stored = page.TargetPage.Layout(LayoutKey);
        SidebarHandle.Refresh();
        NightMetricsSection.IsExpanded = stored.NightMetricsOpen ?? true;
        NightMetricsPart.IsOpen = stored.LaneOpen ?? true;
        // Back across a mode switch keeps the page and only writes its Mode, so the view follows
        // the page both on attach and for as long as it is attached.
        FollowPageMode(page);
        page.PropertyChanged += OnPageModeChanged;
    }

    protected override void OnReleasing()
    {
        if (Page is { } page)
        {
            page.PropertyChanged -= OnPageModeChanged;
        }

        SidebarHandle.Flush();
    }

    private void OnPageModeChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TargetDetailViewModel.Mode) && sender is TargetDetailViewModel page)
        {
            FollowPageMode(page);
        }
    }

    private void FollowPageMode(TargetDetailViewModel page)
    {
        if (Enum.TryParse<TargetPageMode>(page.Mode, out var mode) && mode != Mode)
        {
            Mode = mode;
        }
    }

    // What sits above the night lane, as a sum of heights rather than a bottom edge: the Session
    // metrics section's open body is never charged to the lanes (it scrolls, R2 and R15), and a sum
    // does not move while the body rewraps mid-drag, which a bottom edge did.
    private double AboveTheLane
        => NightHeaderPart.Bounds.Height + NightMetricsSection.Margin.Top + NightMetricsSection.HeaderHeight
            + LaneCard.Margin.Top;

    // A change above the lane moves the floor and the lane's share alike, whether or not the cap moves.
    private void RefitLanes()
    {
        LanesHandle.Refresh();
        FitChart();
    }

    // The lane card takes the cap's remainder, floored so a stored value under it never squashes
    // the plot; whole pixels so the content never runs a fraction past the cap and draws a scroll
    // bar. Folded, the card is its header line's height and takes nothing from the cap.
    private void FitChart()
    {
        if (!NightMetricsPart.IsOpen)
        {
            LaneCard.Height = double.NaN;
        }
        else if (double.IsFinite(LanesRegion.MaxHeight))
        {
            LaneCard.Height = Math.Max(ChartFloor, Math.Floor(LanesRegion.MaxHeight - AboveTheLane));
        }
    }

    // The chevron's fold: the timeline goes with the plot, and the handle has nothing to trade
    // while the lane is a line, so it is off until the lane opens again and no drag stores a
    // height measured against the folded card.
    private void ShowLane()
    {
        TimelineHost.IsVisible = NightMetricsPart.IsOpen;
        LanesHandle.IsEnabled = NightMetricsPart.IsOpen;
        RefitLanes();
    }

    // Folded, the lanes are the sections above and the card's header line, and nothing moves that.
    // Open, the handle travels from the lane at its floor to the frames at their least; with
    // nothing stored the lane has its default height on a window that leaves the frames their rows
    // at rest, and on a shorter one gives height back, down to its floor, before the rows go. The
    // least wins on a window too short for both.
    protected override LanesHandle.Limits LanesLimits()
    {
        if (!NightMetricsPart.IsOpen)
        {
            return new(LanesFloor, LanesFloor, LanesFloor);
        }

        var room = NightReviewRegion.Bounds.Height - LanesHandle.Thickness - FramesMinHeight;
        var min = AboveTheLane + ChartFloor;
        var row = LanesHandle.MeasureFrames(FramesRegion, FramesPart)?.Row ?? 0d;
        return new(min, room, LanesHandle.Clamp(LanesFloor, min, room - ((FrameRowsAtRest - 1) * row)));
    }
}
