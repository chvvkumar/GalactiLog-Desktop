using GalactiLog.Core.Metrics;
using GalactiLog.Core.Settings;
using GalactiLog.Data.Queries;
using Xunit;

namespace GalactiLog.Data.Tests.Queries;

// FrameGrading.RowScore, the one composition of spec 12.4's row score: which deviation each axis
// reads under a baseline, and which axes join the score.
public class FrameGradingRowScoreTests
{
    private static MetricGrade Z(double? z) => new(z, 1d);

    // Every member a different deviation, so a member read in another's place moves the score.
    private static readonly FrameGrading Grading = new(
        SessionHfr: Z(1d), RigHfr: Z(-1d),
        SessionEccentricity: Z(2d), RigEccentricity: Z(-2d),
        SessionFwhm: Z(9d), RigFwhm: Z(-9d),
        DetectedStars: Z(0.5d),
        AduMedian: Z(7d),
        GuidingRms: Z(-7d));

    [Fact]
    public void OverAllThreeAxes_ItIsTheWeightedScoreOfStarsHfrAndEccentricity_UnderTheBaseline()
    {
        Assert.Equal(
            FrameQuality.CombinedScore(0.5d, 1d, 2d)!.Value,
            Grading.RowScore(GradingBaseline.Session, GradeAxes.All)!.Value,
            9);

        // The baseline moves sharpness and roundness to their rig twins; detected stars has none.
        Assert.Equal(
            FrameQuality.CombinedScore(0.5d, -1d, -2d)!.Value,
            Grading.RowScore(GradingBaseline.Rig, GradeAxes.All)!.Value,
            9);
    }

    [Theory]
    [InlineData(GradeAxes.Stars, GradingBaseline.Session, 0.5d)]
    [InlineData(GradeAxes.Stars, GradingBaseline.Rig, 0.5d)]
    [InlineData(GradeAxes.Hfr, GradingBaseline.Session, 1d)]
    [InlineData(GradeAxes.Hfr, GradingBaseline.Rig, -1d)]
    [InlineData(GradeAxes.Eccentricity, GradingBaseline.Session, 2d)]
    [InlineData(GradeAxes.Eccentricity, GradingBaseline.Rig, -2d)]
    public void OverOneAxis_ItIsThatAxisAlone(GradeAxes axis, GradingBaseline baseline, double z)
        => Assert.Equal(50d - (16.7d * z), Grading.RowScore(baseline, axis)!.Value, 9);

    [Fact]
    public void OverTwoAxes_TheThirdIsOutOfIt()
    {
        Assert.Equal(
            FrameQuality.CombinedScore(null, 1d, 2d)!.Value,
            Grading.RowScore(GradingBaseline.Session, GradeAxes.Hfr | GradeAxes.Eccentricity)!.Value,
            9);
        Assert.Equal(
            FrameQuality.CombinedScore(0.5d, null, -2d)!.Value,
            Grading.RowScore(GradingBaseline.Rig, GradeAxes.Stars | GradeAxes.Eccentricity)!.Value,
            9);
    }

    [Fact]
    public void AFrameGradedOnlyOnAnExcludedAxis_HasNoScore()
    {
        var starsOnly = Grading with
        {
            SessionHfr = Z(null), RigHfr = Z(null), SessionEccentricity = Z(null), RigEccentricity = Z(null),
        };

        Assert.NotNull(starsOnly.RowScore(GradingBaseline.Session, GradeAxes.All));
        Assert.Null(starsOnly.RowScore(GradingBaseline.Session, GradeAxes.Hfr | GradeAxes.Eccentricity));
        Assert.Null(starsOnly.RowScore(GradingBaseline.Rig, GradeAxes.Hfr));
    }
}
