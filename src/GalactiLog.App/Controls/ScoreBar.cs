using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace GalactiLog.App.Controls;

/// <summary>
/// The micro bar beside a frame's row score: a rounded track with a rounded fill whose length is
/// <see cref="Value"/> on a 0 to 100 scale. Drawn directly rather than composed from two borders
/// in a grid, because the frame table realises one per row and a control that only renders adds
/// no layout pass of its own.
/// </summary>
/// <remarks>
/// It holds no colour. <see cref="Track"/> and <see cref="Fill"/> are set by the hosting view's
/// styles from theme tokens, so a theme switch repaints it like any other brush property.
/// </remarks>
public sealed class ScoreBar : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<ScoreBar, double>(nameof(Value));

    public static readonly StyledProperty<IBrush?> TrackProperty =
        AvaloniaProperty.Register<ScoreBar, IBrush?>(nameof(Track));

    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<ScoreBar, IBrush?>(nameof(Fill));

    static ScoreBar()
    {
        AffectsRender<ScoreBar>(ValueProperty, TrackProperty, FillProperty);
    }

    /// <summary>The score, 0 to 100. Clamped when drawn; a non-finite value draws no fill.</summary>
    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>The full-length track behind the fill.</summary>
    public IBrush? Track
    {
        get => GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    /// <summary>The filled part, from the left edge.</summary>
    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <summary>The share of the track the fill covers for a score: 0 to 1, and 0 for a value
    /// that is not a number.</summary>
    public static double Fraction(double value)
        => double.IsFinite(value) ? Math.Clamp(value / 100d, 0d, 1d) : 0d;

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0d || bounds.Height <= 0d)
        {
            return;
        }

        var radius = bounds.Height / 2d;
        if (Track is { } track)
        {
            context.DrawRectangle(track, null, bounds, radius, radius);
        }

        var width = bounds.Width * Fraction(Value);
        if (Fill is { } fill && width > 0d)
        {
            // A fill shorter than its own height cannot carry the full corner radius.
            var corner = Math.Min(radius, width / 2d);
            context.DrawRectangle(fill, null, new Rect(0d, 0d, width, bounds.Height), corner, corner);
        }
    }
}
