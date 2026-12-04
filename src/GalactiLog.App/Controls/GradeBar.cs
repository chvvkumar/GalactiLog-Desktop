using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace GalactiLog.App.Controls;

/// <summary>
/// A thin proportion bar of a night's grading tally: good, watch and reject, left to right, each
/// segment as wide as its share of the three counts, over a faint track. With no count it is the
/// track alone, which is how a night whose frames are not loaded reads. The brushes come from the
/// host's styles, so the bar follows the theme.
/// </summary>
public sealed class GradeBar : Control
{
    /// <summary>The space between two drawn segments.</summary>
    public const double SegmentGap = 1d;

    public static readonly StyledProperty<int> GoodProperty =
        AvaloniaProperty.Register<GradeBar, int>(nameof(Good));

    public static readonly StyledProperty<int> WatchProperty =
        AvaloniaProperty.Register<GradeBar, int>(nameof(Watch));

    public static readonly StyledProperty<int> RejectProperty =
        AvaloniaProperty.Register<GradeBar, int>(nameof(Reject));

    public static readonly StyledProperty<IBrush?> GoodBrushProperty =
        AvaloniaProperty.Register<GradeBar, IBrush?>(nameof(GoodBrush));

    public static readonly StyledProperty<IBrush?> WatchBrushProperty =
        AvaloniaProperty.Register<GradeBar, IBrush?>(nameof(WatchBrush));

    public static readonly StyledProperty<IBrush?> RejectBrushProperty =
        AvaloniaProperty.Register<GradeBar, IBrush?>(nameof(RejectBrush));

    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<GradeBar, IBrush?>(nameof(TrackBrush));

    static GradeBar()
    {
        AffectsRender<GradeBar>(
            GoodProperty, WatchProperty, RejectProperty,
            GoodBrushProperty, WatchBrushProperty, RejectBrushProperty, TrackBrushProperty);
    }

    public int Good
    {
        get => GetValue(GoodProperty);
        set => SetValue(GoodProperty, value);
    }

    public int Watch
    {
        get => GetValue(WatchProperty);
        set => SetValue(WatchProperty, value);
    }

    public int Reject
    {
        get => GetValue(RejectProperty);
        set => SetValue(RejectProperty, value);
    }

    public IBrush? GoodBrush
    {
        get => GetValue(GoodBrushProperty);
        set => SetValue(GoodBrushProperty, value);
    }

    public IBrush? WatchBrush
    {
        get => GetValue(WatchBrushProperty);
        set => SetValue(WatchBrushProperty, value);
    }

    public IBrush? RejectBrush
    {
        get => GetValue(RejectBrushProperty);
        set => SetValue(RejectBrushProperty, value);
    }

    public IBrush? TrackBrush
    {
        get => GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    /// <summary>The drawn segments over <paramref name="width"/>, left to right: a count of zero
    /// draws nothing and takes no gap, and the last segment ends at the bar's right edge.</summary>
    public static IReadOnlyList<(double X, double Width, int Band)> Segments(int good, int watch, int reject, double width)
    {
        int[] counts = [Math.Max(0, good), Math.Max(0, watch), Math.Max(0, reject)];
        var total = counts.Sum();
        var drawn = counts.Count(count => count > 0);
        if (total == 0 || width <= 0d)
        {
            return [];
        }

        var ink = Math.Max(0d, width - SegmentGap * (drawn - 1));
        var segments = new List<(double, double, int)>(drawn);
        var x = 0d;
        for (var band = 0; band < counts.Length; band++)
        {
            if (counts[band] == 0)
            {
                continue;
            }

            var share = ink * counts[band] / total;
            segments.Add((x, share, band));
            x += share + SegmentGap;
        }

        return segments;
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        var radius = bounds.Height / 2d;
        var segments = Segments(Good, Watch, Reject, bounds.Width);
        if (segments.Count == 0)
        {
            if (TrackBrush is { } track)
            {
                context.DrawRectangle(track, null, bounds, radius, radius);
            }

            return;
        }

        // One rounded clip over square segments, so only the bar's own two ends are round.
        using (context.PushClip(new RoundedRect(bounds, radius)))
        {
            foreach (var (x, width, band) in segments)
            {
                var brush = band switch { 0 => GoodBrush, 1 => WatchBrush, _ => RejectBrush };
                if (brush is not null)
                {
                    context.DrawRectangle(brush, null, new Rect(x, 0, width, bounds.Height));
                }
            }
        }
    }
}
