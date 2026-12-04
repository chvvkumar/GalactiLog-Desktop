using GalactiLog.Core.Metrics;
using Xunit;

namespace GalactiLog.Core.Tests.Metrics;

// The one text form of a grade axes selection, read by the display.target_page.grade_axes key and
// by the session_grade_axes.axes column.
public class GradeAxesTextTests
{
    [Theory]
    [InlineData("stars,hfr,eccentricity", GradeAxes.All)]
    [InlineData("stars", GradeAxes.Stars)]
    [InlineData("hfr", GradeAxes.Hfr)]
    [InlineData("eccentricity", GradeAxes.Eccentricity)]
    [InlineData("hfr,eccentricity", GradeAxes.Hfr | GradeAxes.Eccentricity)]
    [InlineData("eccentricity,stars", GradeAxes.Stars | GradeAxes.Eccentricity)]
    public void Parse_ReadsTheListedAxes_InAnyOrder(string stored, GradeAxes expected)
        => Assert.Equal(expected, GradeAxesText.Parse(stored));

    [Theory]
    [InlineData(" HFR , Eccentricity ", GradeAxes.Hfr | GradeAxes.Eccentricity)]
    [InlineData("Stars,STARS,stars", GradeAxes.Stars)]
    [InlineData("hfr,,", GradeAxes.Hfr)]
    public void Parse_TrimsIgnoresCaseAndRepeats(string stored, GradeAxes expected)
        => Assert.Equal(expected, GradeAxesText.Parse(stored));

    [Theory]
    [InlineData("hfr,fwhm", GradeAxes.Hfr)]
    [InlineData("sharpness,stars,7", GradeAxes.Stars)]
    public void Parse_IgnoresATokenThatNamesNoAxis(string stored, GradeAxes expected)
        => Assert.Equal(expected, GradeAxesText.Parse(stored));

    /// <summary>A text that names no axis is null and never <see cref="GradeAxes.None"/>, so a
    /// caller falls back to its default rather than grading by nothing.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(",")]
    [InlineData("fwhm,adu")]
    [InlineData("none")]
    public void Parse_NoAxisAtAll_IsNull(string? stored)
        => Assert.Null(GradeAxesText.Parse(stored));

    [Theory]
    [InlineData(GradeAxes.All, "stars,hfr,eccentricity")]
    [InlineData(GradeAxes.Stars, "stars")]
    [InlineData(GradeAxes.Hfr, "hfr")]
    [InlineData(GradeAxes.Eccentricity, "eccentricity")]
    [InlineData(GradeAxes.Stars | GradeAxes.Eccentricity, "stars,eccentricity")]
    [InlineData(GradeAxes.Hfr | GradeAxes.Eccentricity, "hfr,eccentricity")]
    [InlineData(GradeAxes.None, "")]
    public void ToStored_WritesTheAxesInOneFixedOrder(GradeAxes axes, string expected)
        => Assert.Equal(expected, GradeAxesText.ToStored(axes));

    [Fact]
    public void EverySelection_RoundTrips()
    {
        for (var bits = 1; bits <= (int)GradeAxes.All; bits++)
        {
            var axes = (GradeAxes)bits;
            Assert.Equal(axes, GradeAxesText.Parse(GradeAxesText.ToStored(axes)));
        }

        // The empty selection has no stored form to come back from.
        Assert.Null(GradeAxesText.Parse(GradeAxesText.ToStored(GradeAxes.None)));

        // A bit outside the three axes is not written.
        Assert.Equal("hfr", GradeAxesText.ToStored(GradeAxes.Hfr | (GradeAxes)8));
    }

    [Fact]
    public void TheDefaultSettingsValue_ParsesToAllThree()
        => Assert.Equal(GradeAxes.All, GradeAxesText.Parse(new GalactiLog.Core.Settings.TargetPageSettings().GradeAxes));
}
