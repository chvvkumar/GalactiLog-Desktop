using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using GalactiLog.App.ViewModels.TargetDetail;

namespace GalactiLog.App.Controls;

/// <summary>
/// Spec 13's Target detail metric chart, bound to
/// <see cref="ViewModels.TargetDetail.MetricChartViewModel"/> and therefore serving both the
/// cross-session and the per-session chart. All chart behaviour is in the view-model; what is
/// here is the chrome's own: the card, and the compact form's one-line header.
/// </summary>
public partial class MetricChartView : UserControl
{
    /// <summary>The laned form, set by the hosting part and handed to the view-model.</summary>
    public static readonly StyledProperty<bool> IsLanedProperty =
        AvaloniaProperty.Register<MetricChartView, bool>(nameof(IsLaned));

    /// <summary>Content the host places at the end of the pill row.</summary>
    public static readonly StyledProperty<object?> PillRowEndProperty =
        AvaloniaProperty.Register<MetricChartView, object?>(nameof(PillRowEnd));

    /// <summary>Content the host docks at the header line's right end, beside the pill row.</summary>
    public static readonly StyledProperty<object?> HeaderEndProperty =
        AvaloniaProperty.Register<MetricChartView, object?>(nameof(HeaderEnd));

    /// <summary>The compact form: no card of its own, smaller pills, and a pill row that stays on
    /// one line by folding its strips into a menu each when the line cannot hold them: the metric
    /// pills first, then the filter pills or, while the guide trace is drawn, the guide legend.
    /// </summary>
    public static readonly StyledProperty<bool> IsCompactProperty =
        AvaloniaProperty.Register<MetricChartView, bool>(nameof(IsCompact));

    /// <summary>False hides everything under the header line.</summary>
    public static readonly StyledProperty<bool> IsBodyOpenProperty =
        AvaloniaProperty.Register<MetricChartView, bool>(nameof(IsBodyOpen), defaultValue: true);

    /// <summary>True while the metric pills are the Series menu.</summary>
    public static readonly DirectProperty<MetricChartView, bool> SeriesInMenuProperty =
        AvaloniaProperty.RegisterDirect<MetricChartView, bool>(nameof(SeriesInMenu), view => view.SeriesInMenu);

    /// <summary>True while the filter pills are the Scope menu.</summary>
    public static readonly DirectProperty<MetricChartView, bool> ScopeInMenuProperty =
        AvaloniaProperty.RegisterDirect<MetricChartView, bool>(nameof(ScopeInMenu), view => view.ScopeInMenu);

    /// <summary>True while the guide legend is the Layers menu.</summary>
    public static readonly DirectProperty<MetricChartView, bool> LegendInMenuProperty =
        AvaloniaProperty.RegisterDirect<MetricChartView, bool>(nameof(LegendInMenu), view => view.LegendInMenu);

    /// <summary>The width a menu button is taken to need before it has been shown and measured.</summary>
    internal const double MenuReserve = 96d;

    private bool _seriesInMenu;
    private bool _scopeInMenu;
    private bool _legendInMenu;

    // The strips' inline widths as last measured, and the item counts they were measured at.
    private (double Width, int Count) _series = (double.NaN, 0);
    private (double Width, int Count) _scope = (double.NaN, 0);
    private (double Width, int Count) _legend = (double.NaN, 0);

    public MetricChartView()
    {
        InitializeComponent();
        ShowCard();
        LayoutUpdated += (_, _) => FitPillRow();
    }

    public object? PillRowEnd
    {
        get => GetValue(PillRowEndProperty);
        set => SetValue(PillRowEndProperty, value);
    }

    public object? HeaderEnd
    {
        get => GetValue(HeaderEndProperty);
        set => SetValue(HeaderEndProperty, value);
    }

    public bool IsLaned
    {
        get => GetValue(IsLanedProperty);
        set => SetValue(IsLanedProperty, value);
    }

    public bool IsCompact
    {
        get => GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    public bool IsBodyOpen
    {
        get => GetValue(IsBodyOpenProperty);
        set => SetValue(IsBodyOpenProperty, value);
    }

    public bool SeriesInMenu
    {
        get => _seriesInMenu;
        private set => SetAndRaise(SeriesInMenuProperty, ref _seriesInMenu, value);
    }

    public bool ScopeInMenu
    {
        get => _scopeInMenu;
        private set => SetAndRaise(ScopeInMenuProperty, ref _scopeInMenu, value);
    }

    public bool LegendInMenu
    {
        get => _legendInMenu;
        private set => SetAndRaise(LegendInMenuProperty, ref _legendInMenu, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if ((change.Property == IsLanedProperty || change.Property == DataContextProperty)
            && DataContext is MetricChartViewModel chart)
        {
            chart.IsLaned = IsLaned;
        }

        if (change.Property == IsLanedProperty || change.Property == IsCompactProperty)
        {
            ShowCard();
        }

        // Another chart's pills, or the same pills at another text size, are other widths: both
        // strips go back on the line to be measured again.
        if (change.Property == DataContextProperty || change.Property == IsCompactProperty
            || change.Property == TextElement.FontSizeProperty)
        {
            _series = (double.NaN, 0);
            _scope = (double.NaN, 0);
            _legend = (double.NaN, 0);
            SeriesInMenu = false;
            ScopeInMenu = false;
            LegendInMenu = false;
            if (!IsCompact && PillRow is not null)
            {
                PillRow.MaxHeight = double.PositiveInfinity;
            }
        }
    }

    // The overlaid chart sits in its own card; the laned form and the compact form take none.
    private void ShowCard()
    {
        if (ChartCard is null)
        {
            return;
        }

        ChartCard.Classes.Set("card", !IsLaned && !IsCompact);
        Classes.Set("compact", IsCompact);
    }

    // The compact form's pill row is one line. It is made to hold what it has by folding a strip
    // into its menu: the metric pills first, then whichever of the filter pills and the guide
    // legend is shown. The rule is a function of the line's width and the strips' measured widths
    // alone, so a pass that changes nothing ends it. The row is capped at one pill's height while
    // it holds its content; should every fold still leave it short, the cap comes off and the row
    // wraps, because a second line costs height and a clipped pill costs a control.
    private void FitPillRow()
    {
        if (!IsCompact || PillRow.Bounds.Width <= 0d)
        {
            return;
        }

        // A strip whose width is not known is put back on the line and measured by the next pass.
        if (!Measured(MetricPills, MetricPills.ItemCount, ref _series))
        {
            SeriesInMenu = false;
            return;
        }

        var scoped = FilterPills.IsVisible || FiltersMenu.IsVisible;
        if (scoped && !Measured(FilterPills, FilterPills.ItemCount, ref _scope))
        {
            ScopeInMenu = false;
            return;
        }

        var legended = GuideLegend.IsVisible || LegendMenu.IsVisible;
        if (legended && !Measured(GuideLegend, GuideLegend.Children.Count, ref _legend))
        {
            LegendInMenu = false;
            return;
        }

        var need = _series.Width + (scoped ? _scope.Width : 0d) + (legended ? _legend.Width : 0d);
        foreach (var child in PillRow.Children)
        {
            if (child.IsVisible && child != MetricPills && child != MetricsMenu && child != FilterPills
                && child != FiltersMenu && child != GuideLegend && child != LegendMenu)
            {
                need += child.DesiredSize.Width;
            }
        }

        var available = PillRow.Bounds.Width;
        var series = need > available;
        if (series)
        {
            need += MenuWidth(MetricsMenu) - _series.Width;
        }

        var scope = scoped && need > available;
        if (scope)
        {
            need += MenuWidth(FiltersMenu) - _scope.Width;
        }

        var legend = legended && need > available;
        if (legend)
        {
            need += MenuWidth(LegendMenu) - _legend.Width;
        }

        // A strip that is not shown keeps its fold for when it comes back.
        SeriesInMenu = series;
        ScopeInMenu = scoped ? scope : ScopeInMenu;
        LegendInMenu = legended ? legend : LegendInMenu;
        PillRow.MaxHeight = need <= available && GuidingPill is { IsVisible: true, DesiredSize.Height: > 0d } pill
            ? pill.DesiredSize.Height
            : double.PositiveInfinity;
    }

    // A strip's inline width is its measure while it is shown; folded away, the last measure
    // stands for as long as it holds the same number of pills.
    private static bool Measured(Control strip, int count, ref (double Width, int Count) seen)
    {
        if (strip.IsVisible)
        {
            seen = (strip.DesiredSize.Width, count);
            return true;
        }

        return !double.IsNaN(seen.Width) && seen.Count == count;
    }

    private static double MenuWidth(Control menu)
        => menu.IsVisible ? Math.Max(MenuReserve, menu.DesiredSize.Width) : MenuReserve;
}
