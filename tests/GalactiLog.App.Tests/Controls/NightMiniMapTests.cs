using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using GalactiLog.App.Controls;
using GalactiLog.App.ViewModels.TargetDetail;
using Xunit;

namespace GalactiLog.App.Tests.Controls;

// The whole night in a lane header: the band and the capture window drawn at the view-model's
// fractions of the control's width, the window never too thin to see, the words in the tooltip,
// and no colour of the control's own.
public class NightMiniMapTests
{
    private static readonly ImmutableSolidColorBrush Ink = new(Colors.Gainsboro);

    // A nine-hour night whose band runs from 40 minutes in to 50 minutes from the end, with a
    // capture window over the given fractions.
    private static NightOverview Overview(double from, double to) => new(
        [(40d / 540d, 490d / 540d)],
        [(from, to)],
        [new AxisTick(120d / 540d, "22:00"), new AxisTick(240d / 540d, "00:00")],
        "Astronomical night 20:40 to 04:10; frames 22:10 to 23:50",
        540d);

    private static (Window Window, NightMiniMap Map) Show(NightOverview? model, double? width = null)
    {
        var map = new NightMiniMap
        {
            Model = model,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            TrackBrush = Ink,
            EdgeBrush = Ink,
            BandBrush = Ink,
            WindowBrush = Ink,
        };
        if (width is { } value)
        {
            map.Width = value;
        }

        var window = new Window { Width = 600, Height = 200, Content = map };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        // Show plus RunJobs does not drive the render timer, so without this Render never runs.
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        return (window, map);
    }

    [AvaloniaFact]
    public void NightMiniMap_TakesItsOwnSmallSize_AndDrawsTheBandAndTheWindowAtTheirFractions()
    {
        // Red if the map takes the header's whole width, or the window sits anywhere other than
        // its fraction of the night.
        var (window, map) = Show(Overview(0.25d, 0.5d));

        Assert.Equal(NightMiniMap.MapWidth, map.Bounds.Width, 3);
        Assert.Equal(NightMiniMap.MapHeight, map.Bounds.Height, 3);

        var band = Assert.Single(map.LastBands);
        Assert.Equal(map.X(40d / 540d), band.Left, 6);
        Assert.Equal(map.X(490d / 540d), band.Right, 6);

        var drawn = Assert.Single(map.LastWindows);
        Assert.Equal(map.X(0.25d), drawn.Left, 6);
        Assert.Equal(map.X(0.5d), drawn.Right, 6);
        Assert.True(drawn.Top < band.Top && drawn.Bottom > band.Bottom, $"the window {drawn} does not stand past the track {band}");
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(0.5d, 0.5001d)]
    [InlineData(0d, 0.0001d)]
    [InlineData(0.9999d, 1d)]
    public void NightMiniMap_AVeryShortWindow_IsStillABlock_OnTheTrack(double from, double to)
    {
        // Red if a five-minute session is a hairline no one can see, or its widened block runs
        // off either end of the track.
        var (window, map) = Show(Overview(from, to));

        var drawn = Assert.Single(map.LastWindows);
        Assert.True(drawn.Width >= 3d - 1e-6, $"the window is {drawn.Width} wide");
        Assert.True(drawn.Left >= map.X(0d) - 1e-6 && drawn.Right <= map.X(1d) + 1e-6, $"the window {drawn} leaves the track {map.X(0d)} to {map.X(1d)}");
        window.Close();
    }

    [AvaloniaFact]
    public void NightMiniMap_SaysTheNightAndTheWindowInItsToolTip_AndDrawsNothingWithNoModel()
    {
        var (window, map) = Show(Overview(0.25d, 0.5d));
        Assert.Equal("Astronomical night 20:40 to 04:10; frames 22:10 to 23:50", ToolTip.GetTip(map));

        map.Model = null;
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();

        Assert.Null(ToolTip.GetTip(map));
        Assert.Empty(map.LastWindows);
        Assert.Empty(map.LastBands);
        window.Close();
    }

    [AvaloniaFact]
    public void NightMiniMap_OverSeveralNights_DrawsEveryNightsWindow()
    {
        var two = Overview(0.1d, 0.2d) with
        {
            Bands = [(0.05d, 0.45d), (0.55d, 0.95d)],
            Windows = [(0.1d, 0.2d), (0.6d, 0.8d)],
            Marks = [],
        };

        var (window, map) = Show(two, width: 200);

        Assert.Equal(2, map.LastBands.Count);
        Assert.Equal(2, map.LastWindows.Count);
        Assert.Equal(map.X(0.6d), map.LastWindows[1].Left, 6);
        Assert.Equal(map.X(0.8d), map.LastWindows[1].Right, 6);
        window.Close();
    }

    // The choke point NightStrip has: every colour is the host's brush, so a theme swap repaints it.
    [Fact]
    public void NightMiniMapSource_ContainsNoColourLiteral()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "src", "GalactiLog.App")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var source = File.ReadAllText(Path.Combine(directory!.FullName, "src", "GalactiLog.App", "Controls", "NightMiniMap.cs"));

        Assert.DoesNotContain("Color.From", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Color.Parse", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Colors.", source, StringComparison.Ordinal);
        Assert.All(Regex.Matches(source, @"Brushes\.(\w+)"), match => Assert.Equal("Transparent", match.Groups[1].Value));
        Assert.Empty(Regex.Matches(source, @"#(?:[0-9A-Fa-f]{8}|[0-9A-Fa-f]{6})\b"));
    }
}
