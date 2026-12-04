using GalactiLog.App.Controls;
using Xunit;

namespace GalactiLog.App.Tests.Controls;

// The frame table's score bar draws its fill at a share of its track. The share is the one piece
// of arithmetic in the control, so it is what is pinned here.
public class ScoreBarTests
{
    // Red if a score off the 0 to 100 scale draws past the track or backwards, or if a value
    // that is not a number draws anything.
    [Theory]
    [InlineData(0d, 0d)]
    [InlineData(62d, 0.62d)]
    [InlineData(100d, 1d)]
    [InlineData(-0.1d, 0d)]
    [InlineData(100.1d, 1d)]
    [InlineData(double.NaN, 0d)]
    [InlineData(double.PositiveInfinity, 0d)]
    public void Fraction_IsTheScoreOverAHundred_ClampedToTheTrack(double value, double expected)
        => Assert.Equal(expected, ScoreBar.Fraction(value), 9);
}
