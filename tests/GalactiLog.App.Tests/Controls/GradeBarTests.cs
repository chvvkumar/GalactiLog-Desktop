using GalactiLog.App.Controls;
using Xunit;

namespace GalactiLog.App.Tests.Controls;

// The tally bar's geometry: each segment its share of the three counts, a gap between two drawn
// segments, and nothing at all for a night with no count.
public class GradeBarTests
{
    [Fact]
    public void Segments_ShareTheWidthLessTheGaps_InBandOrder()
    {
        var segments = GradeBar.Segments(good: 6, watch: 3, reject: 1, width: 42d);

        Assert.Equal([0, 1, 2], segments.Select(segment => segment.Band));
        Assert.Equal([24d, 12d, 4d], segments.Select(segment => segment.Width));
        Assert.Equal([0d, 25d, 38d], segments.Select(segment => segment.X));
        Assert.Equal(42d, segments[^1].X + segments[^1].Width, 6);
    }

    [Fact]
    public void Segments_AZeroCount_DrawsNothingAndTakesNoGap()
    {
        var segments = GradeBar.Segments(good: 3, watch: 0, reject: 1, width: 41d);

        Assert.Equal([0, 2], segments.Select(segment => segment.Band));
        Assert.Equal([30d, 10d], segments.Select(segment => segment.Width));
        Assert.Equal(31d, segments[1].X);
    }

    [Fact]
    public void Segments_OneBand_IsTheWholeBar()
    {
        var segment = Assert.Single(GradeBar.Segments(good: 0, watch: 0, reject: 7, width: 36d));

        Assert.Equal((0d, 36d, 2), segment);
    }

    [Theory]
    [InlineData(0, 0, 0, 36d)]
    [InlineData(4, 2, 1, 0d)]
    public void Segments_NoCountOrNoWidth_IsEmpty(int good, int watch, int reject, double width)
        => Assert.Empty(GradeBar.Segments(good, watch, reject, width));
}
