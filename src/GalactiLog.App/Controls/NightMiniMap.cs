using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GalactiLog.App.ViewModels.TargetDetail;

namespace GalactiLog.App.Controls;

/// <summary>
/// The whole astronomical night in a lane header: a short track from dusk's hour to dawn's, the
/// astronomical-night band on it and the capture window the lane's chart and timeline span marked
/// over it, so a reader of a ninety-minute plot still sees where in the night it sits.
/// </summary>
/// <remarks>
/// Drawn in <see cref="Render"/> like <see cref="NightStrip"/>, and for its reason: the positions
/// are fractions the view-model computed once, and a handful of rectangles need no visuals of
/// their own. Every colour arrives from the host as a brush; this file holds none. The night and
/// the window in words are the control's tooltip, since a mark this small carries no labels.
/// </remarks>
public sealed class NightMiniMap : Control
{
    /// <summary>The drawn height: the window block, which stands a little past the track.</summary>
    internal const double MapHeight = 16d;

    /// <summary>The width the control asks for when its host does not set one.</summary>
    internal const double MapWidth = 120d;

    private const double TrackTop = 4d;
    private const double TrackHeight = 6d;
    private const double WindowTop = 2d;
    private const double WindowHeight = 10d;
    private const double MarkBottom = 14d;

    // The least a window is drawn, so a five-minute session is still a visible block.
    private const double WindowMinWidth = 3d;
    private const double PenWidth = 1d;
    private const double WindowFillOpacity = 0.45d;

    public static readonly StyledProperty<NightOverview?> ModelProperty =
        AvaloniaProperty.Register<NightMiniMap, NightOverview?>(nameof(Model));

    /// <summary>The track's fill.</summary>
    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<NightMiniMap, IBrush?>(nameof(TrackBrush));

    /// <summary>The track's outline and the hour marks under it.</summary>
    public static readonly StyledProperty<IBrush?> EdgeBrushProperty =
        AvaloniaProperty.Register<NightMiniMap, IBrush?>(nameof(EdgeBrush));

    /// <summary>The astronomical-night band's fill.</summary>
    public static readonly StyledProperty<IBrush?> BandBrushProperty =
        AvaloniaProperty.Register<NightMiniMap, IBrush?>(nameof(BandBrush));

    /// <summary>The capture window's outline, and its fill at reduced opacity.</summary>
    public static readonly StyledProperty<IBrush?> WindowBrushProperty =
        AvaloniaProperty.Register<NightMiniMap, IBrush?>(nameof(WindowBrush));

    static NightMiniMap()
    {
        AffectsRender<NightMiniMap>(ModelProperty, TrackBrushProperty, EdgeBrushProperty, BandBrushProperty, WindowBrushProperty);
    }

    public NightOverview? Model
    {
        get => GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    public IBrush? TrackBrush
    {
        get => GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public IBrush? EdgeBrush
    {
        get => GetValue(EdgeBrushProperty);
        set => SetValue(EdgeBrushProperty, value);
    }

    public IBrush? BandBrush
    {
        get => GetValue(BandBrushProperty);
        set => SetValue(BandBrushProperty, value);
    }

    public IBrush? WindowBrush
    {
        get => GetValue(WindowBrushProperty);
        set => SetValue(WindowBrushProperty, value);
    }

    /// <summary>The capture windows as the last render drew them, in this control's coordinates.</summary>
    internal IReadOnlyList<Rect> LastWindows { get; private set; } = [];

    /// <summary>The astronomical-night bands as the last render drew them.</summary>
    internal IReadOnlyList<Rect> LastBands { get; private set; } = [];

    /// <summary>The x of a fraction of the whole night.</summary>
    internal double X(double fraction) => PenWidth / 2d + (fraction * Math.Max(0d, Bounds.Width - PenWidth));

    protected override Size MeasureOverride(Size availableSize)
        => new(double.IsFinite(availableSize.Width) ? Math.Min(availableSize.Width, MapWidth) : MapWidth, MapHeight);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ModelProperty)
        {
            ToolTip.SetTip(this, Model?.ToolTipText);
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        // The whole control answers the pointer, so the tooltip opens anywhere on it.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));

        var bands = new List<Rect>();
        var windows = new List<Rect>();
        if (Model is { } model)
        {
            var track = new Rect(X(0d), TrackTop, X(1d) - X(0d), TrackHeight);
            var edge = EdgeBrush is null ? null : new Pen(EdgeBrush, PenWidth);
            context.DrawRectangle(TrackBrush, edge, track, TrackHeight / 2d, TrackHeight / 2d);

            foreach (var (start, end) in model.Bands)
            {
                var band = new Rect(X(start), TrackTop, X(end) - X(start), TrackHeight);
                context.FillRectangle(BandBrush ?? Brushes.Transparent, band);
                bands.Add(band);
            }

            if (edge is not null)
            {
                foreach (var mark in model.Marks)
                {
                    var x = X(mark.Fraction);
                    context.DrawLine(edge, new Point(x, TrackTop + TrackHeight), new Point(x, MarkBottom));
                }
            }

            // The window keeps its centre when it is widened to the least width, and stays on the track.
            foreach (var (start, end) in model.Windows)
            {
                var width = Math.Max(WindowMinWidth, X(end) - X(start));
                var left = Math.Clamp(((X(start) + X(end)) / 2d) - (width / 2d), X(0d), Math.Max(X(0d), X(1d) - width));
                var window = new Rect(left, WindowTop, width, WindowHeight);
                if (WindowBrush is { } ink)
                {
                    using (context.PushOpacity(WindowFillOpacity))
                    {
                        context.FillRectangle(ink, window, 2f);
                    }

                    context.DrawRectangle(null, new Pen(ink, PenWidth), window, 2d, 2d);
                }

                windows.Add(window);
            }
        }

        LastBands = bands;
        LastWindows = windows;
    }
}
