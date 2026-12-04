using GalactiLog.App.Services;
using GalactiLog.App.ViewModels.Dashboard;
using GalactiLog.App.ViewModels.TargetDetail;
using GalactiLog.Core.Metrics;
using GalactiLog.Core.Settings;
using GalactiLog.Data.Queries;
using Xunit;

namespace GalactiLog.App.Tests.ViewModels;

/// <summary>
/// Spec 12.4's per-frame quality grading on the view-model side: the six graded cells, their
/// tooltips, the row score, the tally and the "Compare to" toggle. Plain xunit facts: no window,
/// no dispatcher, no database. The grading arrives on the read model, exactly as
/// <c>SessionDetailQuery</c> hands it over.
/// </summary>
public class FrameGradingViewModelTests
{
    private static MetricGrade Grade(double? z, double? median) => new(z, median);

    private static readonly MetricGrade None = new(null, null);

    /// <summary>A grading with every member ungraded, so a test names only the ones it
    /// asserts.</summary>
    private static FrameGrading Grading(
        MetricGrade? sessionHfr = null,
        MetricGrade? rigHfr = null,
        MetricGrade? sessionEccentricity = null,
        MetricGrade? rigEccentricity = null,
        MetricGrade? sessionFwhm = null,
        MetricGrade? rigFwhm = null,
        MetricGrade? detectedStars = null,
        MetricGrade? aduMedian = null,
        MetricGrade? guidingRms = null)
        => new(
            sessionHfr ?? None, rigHfr ?? None,
            sessionEccentricity ?? None, rigEccentricity ?? None,
            sessionFwhm ?? None, rigFwhm ?? None,
            detectedStars ?? None,
            aduMedian ?? None,
            guidingRms ?? None);

    private static FrameRow Frame(
        double? medianHfr = null,
        double? eccentricity = null,
        double? fwhm = null,
        int? detectedStars = null,
        double? guidingRmsArcsec = null,
        double? aduMedian = null,
        bool isHfrOutlier = false,
        bool isEccentricityOutlier = false,
        FrameGrading? grading = null,
        string fileName = "frame.fits")
        => FrameTableViewModelTests.Frame(
            fileName: fileName,
            medianHfr: medianHfr,
            eccentricity: eccentricity,
            fwhm: fwhm,
            detectedStars: detectedStars,
            guidingRmsArcsec: guidingRmsArcsec,
            aduMedian: aduMedian,
            isHfrOutlier: isHfrOutlier,
            isEccentricityOutlier: isEccentricityOutlier) with
        { Grading = grading };

    private static FrameRowViewModel Row(FrameRow row, GradingBaseline baseline = GradingBaseline.Session)
        => new(row, Columns(), TimeZoneInfo.Utc, use24Hour: true, baseline);

    private static IReadOnlyList<ColumnViewModel> Columns()
        => [.. FrameColumns.All.Select(column => new ColumnViewModel(
            column.Key, column.Title, isVisible: true, canHide: true, isGroupEnabled: true,
            isNumeric: column.IsNumeric))];

    private sealed class TableHarness
    {
        public DisplaySettings Display { get; private set; } = new();

        public TargetPageState TargetPage { get; private set; } = null!;

        public FrameTableViewModel Table { get; private set; } = null!;

        public List<Func<DisplaySettings, DisplaySettings>> Writes { get; } = [];

        /// <summary>The night writes the holder queued, in order: a null text is "use the
        /// default". Read after <see cref="SettleNightSaves"/>.</summary>
        public List<(Guid TargetId, DateOnly Night, string? Axes)> NightSaves { get; } = [];

        public void SettleNightSaves() => TargetPage.PendingNightGradeAxes.Wait(TimeSpan.FromSeconds(30));

        /// <summary>Another table on this harness's holder, which is another night of the same
        /// page or the same night rebuilt.</summary>
        public FrameTableViewModel AnotherTable(
            IReadOnlyList<FrameRow> frames,
            string? groupKey = null,
            IReadOnlyList<DateOnly>? nights = null,
            IReadOnlyDictionary<DateOnly, GradeAxes>? storedGradeAxes = null)
            => new(
                frames,
                Display,
                new DisplayColumnWriter(() => Display, _ => { }),
                new ShellIntegration(copyText: _ => Task.CompletedTask, start: _ => null),
                openPreview: null,
                new GeneralSettings { Timezone = "UTC", Use24HTime = true },
                getHeaders: _ => null,
                targetPage: TargetPage,
                groupKey: groupKey,
                nights: nights,
                storedGradeAxes: storedGradeAxes);

        public static TableHarness Create(
            IReadOnlyList<FrameRow> frames,
            TargetPageSettings? stored = null,
            string? groupKey = null,
            IReadOnlyList<DateOnly>? nights = null,
            IReadOnlyDictionary<DateOnly, GradeAxes>? storedGradeAxes = null)
        {
            var harness = new TableHarness();
            var writer = new DisplayColumnWriter(
                () => harness.Display,
                value => harness.Display = value);

            harness.TargetPage = new TargetPageState(
                stored,
                mutate =>
                {
                    harness.Writes.Add(mutate);
                    harness.Display = mutate(harness.Display);
                },
                (targetId, night, axes) =>
                {
                    lock (harness.NightSaves)
                    {
                        harness.NightSaves.Add((targetId, night, axes));
                    }
                });

            harness.Table = new FrameTableViewModel(
                frames,
                harness.Display,
                writer,
                new ShellIntegration(
                    copyText: _ => Task.CompletedTask,
                    start: _ => null),
                openPreview: null,
                new GeneralSettings { Timezone = "UTC", Use24HTime = true },
                getHeaders: _ => null,
                targetPage: harness.TargetPage,
                groupKey: groupKey,
                nights: nights,
                storedGradeAxes: storedGradeAxes);

            return harness;
        }
    }

    // ---- the cell --------------------------------------------------------------------

    [Fact]
    public void ACell_CarriesItsBandAndItsText()
    {
        var row = Row(Frame(medianHfr: 2.80d, grading: Grading(sessionHfr: Grade(1.9d, 2.10d))));

        Assert.Equal("2.80", row.HfrCell.Text);
        Assert.Equal(QualityBand.Watch, row.HfrCell.Band);
        Assert.False(row.HfrCell.IsBetter);
        Assert.True(row.HfrCell.IsWatch);
        Assert.False(row.HfrCell.IsReject);
    }

    [Fact]
    public void ANeutralCell_CarriesNoBandClass()
    {
        // Spec 12.4's band table gives neutral ColorTextPrimary, "which is to say no mark", so the
        // absence of the three classes is the neutral ink and there is no fourth flag to set.
        var row = Row(Frame(medianHfr: 2.20d, grading: Grading(sessionHfr: Grade(0.4d, 2.10d))));

        Assert.Equal(QualityBand.Neutral, row.HfrCell.Band);
        Assert.False(row.HfrCell.IsBetter);
        Assert.False(row.HfrCell.IsWatch);
        Assert.False(row.HfrCell.IsReject);
    }

    [Theory]
    [InlineData(1.9d, 2.10d, "HFR 2.80, 1.9 MAD units worse than the session median 2.10")]
    [InlineData(-1.9d, 2.10d, "HFR 2.80, 1.9 MAD units better than the session median 2.10")]
    [InlineData(3.44d, 2.00d, "HFR 2.80, 3.4 MAD units worse than the session median 2.00")]
    // Task 3 review P3: exactly zero is not an improvement. The direction word was z > 0, so a
    // frame carrying its own group's median rendered "0.0 MAD units better", which claims an
    // improvement of nothing. At or above the median is worse and only below it is better.
    [InlineData(0d, 2.10d, "HFR 2.80, 0.0 MAD units worse than the session median 2.10")]
    [InlineData(-0.04d, 2.10d, "HFR 2.80, 0.0 MAD units better than the session median 2.10")]
    public void TheTooltip_MatchesTheSpecifiedFormat(double z, double median, string expected)
    {
        var row = Row(Frame(medianHfr: 2.80d, grading: Grading(sessionHfr: Grade(z, median))));

        Assert.Equal(expected, row.HfrCell.Tooltip);
        Assert.True(row.HfrCell.HasTooltip);
    }

    [Fact]
    public void AnUngradedCell_CarriesNoTooltip()
    {
        // Spec 12.4: "an empty claim reads as a claim". The tooltip is null, not empty, so the
        // markup's ToolTip.Tip binds a null and Avalonia renders no tooltip at all.
        var row = Row(Frame(medianHfr: 2.80d, grading: Grading(sessionHfr: Grade(null, 2.10d))));

        Assert.Null(row.HfrCell.Tooltip);
        Assert.False(row.HfrCell.HasTooltip);
    }

    [Fact]
    public void ACellWithNoValue_CarriesNoTooltip()
    {
        var row = Row(Frame(medianHfr: null, grading: Grading(sessionHfr: Grade(1.9d, 2.10d))));

        Assert.Equal(MetricText.Missing, row.HfrCell.Text);
        Assert.Null(row.HfrCell.Tooltip);
    }

    [Fact]
    public void ACellWhoseBaselineHasNoMedian_CarriesNoTooltip()
    {
        var row = Row(Frame(medianHfr: 2.80d, grading: Grading(sessionHfr: Grade(1.9d, null))));

        Assert.Null(row.HfrCell.Tooltip);
    }

    [Fact]
    public void TheTooltip_SaysMadUnits_AndNeverSigma()
    {
        // Ruling C2 and spec 12.4: there is no 1.4826 consistency scaling anywhere in this port or
        // in the web application, and every label, tooltip and help paragraph says "MAD units".
        var row = Row(Frame(
            medianHfr: 2.80d,
            eccentricity: 0.55d,
            fwhm: 3.10d,
            detectedStars: 900,
            guidingRmsArcsec: 0.62d,
            aduMedian: 1800d,
            grading: Grading(
                sessionHfr: Grade(1.9d, 2.10d),
                sessionEccentricity: Grade(2.0d, 0.40d),
                sessionFwhm: Grade(1.6d, 2.90d),
                detectedStars: Grade(1.2d, 1100d),
                guidingRms: Grade(2.4d, 0.48d),
                aduMedian: Grade(1.7d, 1500d))));

        foreach (var tooltip in new[]
        {
            row.HfrCell.Tooltip, row.EccentricityCell.Tooltip, row.FwhmCell.Tooltip,
            row.DetectedStarsCell.Tooltip, row.GuidingRmsCell.Tooltip, row.AduMedianCell.Tooltip,
        })
        {
            Assert.NotNull(tooltip);
            Assert.Contains("MAD units", tooltip, StringComparison.Ordinal);
            Assert.DoesNotContain("sigma", tooltip, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void TheTooltip_NamesTheActiveBaseline()
    {
        var frame = Frame(
            medianHfr: 2.80d,
            grading: Grading(
                sessionHfr: Grade(1.9d, 2.10d),
                rigHfr: Grade(0.5d, 2.50d)));

        Assert.Contains("session median 2.10", Row(frame).HfrCell.Tooltip!, StringComparison.Ordinal);
        Assert.Contains(
            "rig median 2.50",
            Row(frame, GradingBaseline.Rig).HfrCell.Tooltip!,
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheThreeSignalMetrics_AlwaysSaySession()
    {
        // Spec 12.4's Compare to block: the toggle governs the sharpness and roundness metrics
        // only, so the baseline word on the three signal cells is the one their number was
        // actually measured against whatever the toggle says.
        var row = Row(
            Frame(
                detectedStars: 900,
                guidingRmsArcsec: 0.62d,
                aduMedian: 1800d,
                grading: Grading(
                    detectedStars: Grade(1.2d, 1100d),
                    guidingRms: Grade(2.4d, 0.48d),
                    aduMedian: Grade(1.7d, 1500d))),
            GradingBaseline.Rig);

        Assert.Contains("session median", row.DetectedStarsCell.Tooltip!, StringComparison.Ordinal);
        Assert.Contains("session median", row.GuidingRmsCell.Tooltip!, StringComparison.Ordinal);
        Assert.Contains("session median", row.AduMedianCell.Tooltip!, StringComparison.Ordinal);
        Assert.DoesNotContain("rig median", row.DetectedStarsCell.Tooltip!, StringComparison.Ordinal);
    }

    // ---- the outlier flag on a cell --------------------------------------------------

    // Red if a cell's wash is decided by anything but the query's own flag for its metric, if a
    // flagged cell goes unmarked because its deviation is mild or missing, or if the watch band
    // stops softening the mark.
    [Fact]
    public void AFlaggedCell_IsARejectOutlier_UnlessItsDeviationIsInTheWatchBand()
    {
        var frame = Frame(
            medianHfr: 3.4d,
            eccentricity: 0.61d,
            fwhm: 4.4d,
            isHfrOutlier: true,
            isEccentricityOutlier: true,
            grading: Grading(
                sessionHfr: Grade(2.0d, 2.1d),
                rigHfr: Grade(3.5d, 2.0d),
                sessionFwhm: Grade(3.5d, 3.0d)));

        var row = Row(frame);

        // Watch band under the session baseline: the milder mark.
        Assert.True(row.HfrCell.IsOutlier);
        Assert.True(row.HfrCell.IsOutlierWatch);
        Assert.False(row.HfrCell.IsOutlierReject);

        // Flagged with no usable deviation: the flag is the verdict.
        Assert.True(row.EccentricityCell.IsOutlierReject);
        Assert.False(row.EccentricityCell.IsOutlierWatch);

        // A reject band without the flag is a band and not an outlier: no wash.
        Assert.False(row.FwhmCell.IsOutlier);
        Assert.False(row.FwhmCell.IsOutlierWatch);
        Assert.False(row.FwhmCell.IsOutlierReject);

        // The flag does not move with the baseline; the band it is drawn in does.
        row.ApplyBaseline(GradingBaseline.Rig);
        Assert.True(row.HfrCell.IsOutlierReject);
        Assert.False(row.HfrCell.IsOutlierWatch);
    }

    [Fact]
    public void TheThreeLaterFlags_ReachTheirOwnCells()
    {
        var row = Row(FrameTableViewModelTests.Frame(
            fwhm: 4.4d, detectedStars: 288, guidingRmsArcsec: 1.12d,
            isFwhmOutlier: true, isStarsOutlier: true, isGuidingRmsOutlier: true));

        Assert.True(row.FwhmCell.IsOutlierReject);
        Assert.True(row.DetectedStarsCell.IsOutlierReject);
        Assert.True(row.GuidingRmsCell.IsOutlierReject);
        Assert.False(row.HfrCell.IsOutlier);
        Assert.False(row.EccentricityCell.IsOutlier);
        Assert.False(row.AduMedianCell.IsOutlier);
    }

    // ---- the row score ---------------------------------------------------------------

    // Red if the Score cell prints a figure off its own 0 to 100 scale, a negative zero, or a
    // figure for a row with no grade; or if the three band flags stop being exclusive.
    [Theory]
    [InlineData(-3.2d, "100", true, false, false)]
    [InlineData(0d, "50", true, false, false)]
    [InlineData(1.0d, "33", false, true, false)]
    [InlineData(3.2d, "0", false, false, true)]
    public void TheScoreCell_ReadsOnTheBarsScale_InOneBand(double z, string text, bool good, bool watch, bool reject)
    {
        var row = Row(Frame(grading: Grading(
            sessionHfr: Grade(z, 2.0d),
            sessionEccentricity: Grade(z, 0.4d),
            detectedStars: Grade(z, 1400d))));

        Assert.True(row.HasScore);
        Assert.Equal(text, row.ScoreText);
        Assert.Equal(row.RowScore!.Value, row.ScoreValue);
        Assert.Equal(good, row.IsScoreGood);
        Assert.Equal(watch, row.IsScoreWatch);
        Assert.Equal(reject, row.IsScoreReject);
    }

    [Fact]
    public void AnUngradedRow_HasNoScoreToDraw()
    {
        var row = Row(Frame(medianHfr: 2.0d));

        Assert.False(row.HasScore);
        Assert.Equal(MetricText.Missing, row.ScoreText);
        Assert.False(row.IsScoreGood);
        Assert.False(row.IsScoreWatch);
        Assert.False(row.IsScoreReject);
    }

    [Fact]
    public void TheRowScore_IsTheWeightedMeanOfTheThreeAxes()
    {
        var row = Row(Frame(
            medianHfr: 2.80d,
            eccentricity: 0.55d,
            detectedStars: 900,
            grading: Grading(
                sessionHfr: Grade(2.0d, 2.10d),
                sessionEccentricity: Grade(2.0d, 0.40d),
                detectedStars: Grade(2.0d, 1100d))));

        Assert.Equal(FrameQuality.CombinedScore(2.0d, 2.0d, 2.0d), row.RowScore);
        Assert.Equal(50d - (16.7d * 2d), row.RowScore!.Value, 9);
        Assert.Equal(QualityBand.Reject, row.ScoreBand);
        Assert.True(row.IsScoreReject);

        // The signal axis is session graded whichever way the toggle is set, and sharpness and
        // roundness follow it, which is the web's own composition in SessionAccordionCard.tsx.
        var rig = Row(
            Frame(
                medianHfr: 2.80d,
                eccentricity: 0.55d,
                detectedStars: 900,
                grading: Grading(
                    sessionHfr: Grade(2.0d, 2.10d),
                    rigHfr: Grade(0d, 2.80d),
                    sessionEccentricity: Grade(2.0d, 0.40d),
                    rigEccentricity: Grade(0d, 0.55d),
                    detectedStars: Grade(2.0d, 1100d))),
            GradingBaseline.Rig);

        Assert.Equal(FrameQuality.CombinedScore(2.0d, 0d, 0d), rig.RowScore);
    }

    [Fact]
    public void ARowWithNoAxis_HasNoScore()
    {
        var row = Row(Frame(medianHfr: 2.80d, grading: Grading(sessionFwhm: Grade(1.0d, 2.90d))));

        Assert.Null(row.RowScore);
        Assert.Null(row.ScoreBand);
        Assert.False(row.IsScoreWatch);
        Assert.False(row.IsScoreReject);
    }

    [Fact]
    public void ApplyBaseline_RebuildsTheSixCellsAndTheScore()
    {
        var row = Row(Frame(
            medianHfr: 2.80d,
            eccentricity: 0.55d,
            fwhm: 3.10d,
            detectedStars: 900,
            grading: Grading(
                sessionHfr: Grade(3.2d, 2.10d),
                rigHfr: Grade(-1.4d, 2.95d),
                sessionEccentricity: Grade(3.2d, 0.40d),
                rigEccentricity: Grade(-1.4d, 0.60d),
                sessionFwhm: Grade(3.2d, 2.50d),
                rigFwhm: Grade(-1.4d, 3.30d),
                detectedStars: Grade(0d, 900d))));

        Assert.Equal(QualityBand.Reject, row.HfrCell.Band);
        Assert.Equal(QualityBand.Reject, row.EccentricityCell.Band);
        Assert.Equal(QualityBand.Reject, row.FwhmCell.Band);
        var before = row.RowScore;

        var raised = new List<string>();
        row.PropertyChanged += (_, e) => raised.Add(e.PropertyName ?? "");

        row.ApplyBaseline(GradingBaseline.Rig);

        Assert.Equal(QualityBand.Better, row.HfrCell.Band);
        Assert.Equal(QualityBand.Better, row.EccentricityCell.Band);
        Assert.Equal(QualityBand.Better, row.FwhmCell.Band);
        Assert.NotEqual(before, row.RowScore);

        Assert.Contains(nameof(FrameRowViewModel.HfrCell), raised);
        Assert.Contains(nameof(FrameRowViewModel.EccentricityCell), raised);
        Assert.Contains(nameof(FrameRowViewModel.FwhmCell), raised);
        Assert.Contains(nameof(FrameRowViewModel.DetectedStarsCell), raised);
        Assert.Contains(nameof(FrameRowViewModel.GuidingRmsCell), raised);
        Assert.Contains(nameof(FrameRowViewModel.AduMedianCell), raised);
        Assert.Contains(nameof(FrameRowViewModel.RowScore), raised);
    }

    // ---- the tally -------------------------------------------------------------------

    private static FrameRow Scored(double axisZ, string fileName)
        => Frame(
            fileName: fileName,
            medianHfr: 2.80d,
            eccentricity: 0.55d,
            detectedStars: 900,
            grading: Grading(
                sessionHfr: Grade(axisZ, 2.10d),
                sessionEccentricity: Grade(axisZ, 0.40d),
                detectedStars: Grade(axisZ, 1100d)));

    [Fact]
    public void TheTally_CountsBetterAndNeutralAsGood()
    {
        // Scores: -2 gives 83.4 (better), 0 gives 50 (neutral), 1 gives 33.3 (watch), 2 gives 16.6
        // (reject). Better and neutral are one count, which is what makes three counts out of four
        // bands: the watch band exists to be looked at, not to be excluded.
        var harness = TableHarness.Create([
            Scored(-2d, "better.fits"),
            Scored(0d, "neutral.fits"),
            Scored(1d, "watch.fits"),
            Scored(2d, "reject.fits"),
        ]);

        Assert.Equal(2, harness.Table.GoodCount);
        Assert.Equal(1, harness.Table.WatchCount);
        Assert.Equal(1, harness.Table.RejectCount);
        Assert.Equal(0, harness.Table.UngradedCount);
        Assert.True(harness.Table.HasTally);
        Assert.Contains("Good 2", harness.Table.TallyText, StringComparison.Ordinal);
        Assert.Contains("Watch 1", harness.Table.TallyText, StringComparison.Ordinal);
        Assert.Contains("Reject 1", harness.Table.TallyText, StringComparison.Ordinal);
    }

    [Fact]
    public void TheTally_IsOverTheLoadedNight_NotTheFilteredRows()
    {
        // Spec 12.4 says "the loaded night's frames". A tally that moved with the outlier filter
        // would make Task 4's Copy Frame List dialog disagree with the table.
        var harness = TableHarness.Create([
            Scored(-2d, "good.fits"),
            Scored(2d, "reject.fits") with { IsHfrOutlier = true },
        ]);

        Assert.Equal(1, harness.Table.GoodCount);
        Assert.Equal(1, harness.Table.RejectCount);

        harness.Table.SetOutlierFilter(FrameOutlierFilter.Hfr);

        Assert.Single(harness.Table.Rows);
        Assert.Equal(1, harness.Table.GoodCount);
        Assert.Equal(1, harness.Table.RejectCount);
    }

    [Fact]
    public void TheTally_ReportsTheUngradedCount_OnlyWhenThereIsOne()
    {
        var graded = TableHarness.Create([Scored(0d, "a.fits")]);
        Assert.Equal(0, graded.Table.UngradedCount);
        Assert.DoesNotContain("ungraded", graded.Table.TallyText, StringComparison.Ordinal);

        var mixed = TableHarness.Create([Scored(0d, "a.fits"), Frame(medianHfr: 2.8d, fileName: "b.fits")]);
        Assert.Equal(1, mixed.Table.UngradedCount);
        Assert.Contains("1 ungraded", mixed.Table.TallyText, StringComparison.Ordinal);
    }

    [Fact]
    public void TheTally_RecomputesOnABaselineFlip()
    {
        var frame = Frame(
            medianHfr: 2.80d,
            eccentricity: 0.55d,
            detectedStars: 900,
            grading: Grading(
                sessionHfr: Grade(3d, 2.10d),
                rigHfr: Grade(-3d, 3.40d),
                sessionEccentricity: Grade(3d, 0.40d),
                rigEccentricity: Grade(-3d, 0.70d),
                detectedStars: Grade(0d, 900d)));
        var harness = TableHarness.Create([frame]);

        Assert.Equal(1, harness.Table.RejectCount);
        Assert.Equal(0, harness.Table.GoodCount);

        harness.TargetPage.GradingBaseline = GradingBaseline.Rig;

        Assert.Equal(0, harness.Table.RejectCount);
        Assert.Equal(1, harness.Table.GoodCount);
    }

    /// <summary>The roadmap's own Verify clause: a frame in the reject band that carries no flag
    /// is not what the outlier filter shows. The flags and the bands are two different marks, and
    /// only the flags feed the filter, the findings' counts and the night strip's tall ticks.
    /// </summary>
    [Fact]
    public void TheOutlierFilter_StillEqualsTheFlags_AndNotTheBands()
    {
        var harness = TableHarness.Create([
            // Reject band, no flag.
            Scored(3d, "banded.fits"),
            // Flagged, and its own score is comfortably good.
            Scored(-3d, "flagged.fits") with { IsHfrOutlier = true },
        ]);

        Assert.Equal(1, harness.Table.RejectCount);

        harness.Table.SetOutlierFilter(FrameOutlierFilter.Hfr);

        var shown = Assert.Single(harness.Table.Rows);
        Assert.Equal("flagged.fits", shown.FileName);
        Assert.True(shown.IsHfrOutlier);
        Assert.Equal(QualityBand.Better, shown.ScoreBand);

        // The banded frame is out of the filtered view although it is the reject one.
        Assert.DoesNotContain(harness.Table.Rows, row => row.FileName == "banded.fits");
    }

    // ---- the toggle and its persistence -----------------------------------------------

    [Fact]
    public void SetGradingBaseline_WritesTheDisplayDocument()
    {
        var harness = TableHarness.Create([Scored(0d, "a.fits")]);

        harness.TargetPage.GradingBaseline = GradingBaseline.Rig;

        Assert.Single(harness.Writes);
        Assert.Equal("rig", harness.Display.TargetPage.GradingBaseline);

        harness.TargetPage.GradingBaseline = GradingBaseline.Session;

        Assert.Equal("session", harness.Display.TargetPage.GradingBaseline);
    }

    /// <summary>P13 phase review P2-1: the holder is process wide, so a table built after a flip
    /// takes the flipped value. A per-card snapshot passes every other case in this file and fails
    /// this one.</summary>
    [Fact]
    public void TheBaseline_SurvivesMovingToAnotherNight()
    {
        var frame = Frame(
            medianHfr: 2.80d,
            eccentricity: 0.55d,
            detectedStars: 900,
            grading: Grading(
                sessionHfr: Grade(3d, 2.10d),
                rigHfr: Grade(-3d, 3.40d),
                sessionEccentricity: Grade(3d, 0.40d),
                rigEccentricity: Grade(-3d, 0.70d),
                detectedStars: Grade(0d, 900d)));

        var harness = TableHarness.Create([frame]);
        harness.TargetPage.GradingBaseline = GradingBaseline.Rig;

        // The next night's table, on the same holder.
        var next = new FrameTableViewModel(
            [frame],
            harness.Display,
            new DisplayColumnWriter(() => harness.Display, _ => { }),
            new ShellIntegration(copyText: _ => Task.CompletedTask, start: _ => null),
            openPreview: null,
            new GeneralSettings { Timezone = "UTC", Use24HTime = true },
            getHeaders: _ => null,
            targetPage: harness.TargetPage);

        Assert.Equal(QualityBand.Better, next.Rows[0].HfrCell.Band);
        Assert.Equal(1, next.GoodCount);
    }

    [Fact]
    public void AFreshProfile_ComparesToTheSession()
    {
        var holder = new TargetPageState();

        Assert.Equal(GradingBaseline.Session, holder.GradingBaseline);
        Assert.Equal("session", new TargetPageSettings().GradingBaseline);
    }

    /// <summary>Spec 5.8.2's closing sentence: a stored value outside a key's listed set reads as
    /// that key's default rather than throwing.</summary>
    [Fact]
    public void AStoredJunkBaseline_ReadsAsSession()
    {
        Assert.Equal(
            GradingBaseline.Session,
            new TargetPageState(new TargetPageSettings { GradingBaseline = "sideways" }).GradingBaseline);
        Assert.Equal(
            GradingBaseline.Session,
            new TargetPageState(new TargetPageSettings { GradingBaseline = "" }).GradingBaseline);

        // And the one value that is not the default parses, case insensitively and ordinally.
        Assert.Equal(
            GradingBaseline.Rig,
            new TargetPageState(new TargetPageSettings { GradingBaseline = "RIG" }).GradingBaseline);
    }

    // ---- the grade axes ----------------------------------------------------------------
    //
    // Which of the three axes feed the row score: one default for the profile and a night's own
    // selection over it. The cells keep their own bands whatever the selection is; the score, its
    // band, the row's tint classes and the tally follow it.

    private const string Group = "20000000-0000-0000-0000-000000000000";

    private static readonly DateOnly NightA = new(2025, 3, 1);

    private static readonly DateOnly NightB = new(2025, 3, 2);

    /// <summary>A frame whose axes disagree: star count on the baseline, HFR and eccentricity
    /// three deviations out. Over all three it scores 50 - 16.7 x 1.5 = 24.95, a reject; by star
    /// count alone 50, good; by HFR, by eccentricity or by the two together -0.1, a reject.</summary>
    private static FrameRow Split(string fileName)
        => Frame(
            fileName: fileName,
            medianHfr: 2.80d,
            eccentricity: 0.55d,
            detectedStars: 900,
            grading: Grading(
                sessionHfr: Grade(3d, 2.10d),
                sessionEccentricity: Grade(3d, 0.40d),
                detectedStars: Grade(0d, 900d)));

    private static IReadOnlyList<DateOnly> OneNight(DateOnly night, int frames) => [.. Enumerable.Repeat(night, frames)];

    [Theory]
    [InlineData(GradeAxes.All, 24.95d, QualityBand.Reject)]
    [InlineData(GradeAxes.Stars, 50d, QualityBand.Neutral)]
    [InlineData(GradeAxes.Hfr, -0.1d, QualityBand.Reject)]
    [InlineData(GradeAxes.Eccentricity, -0.1d, QualityBand.Reject)]
    [InlineData(GradeAxes.Hfr | GradeAxes.Eccentricity, -0.1d, QualityBand.Reject)]
    [InlineData(GradeAxes.Stars | GradeAxes.Hfr, 33.3d, QualityBand.Watch)]
    public void TheRowScore_IsComposedFromTheSelectedAxesAlone(GradeAxes axes, double score, QualityBand band)
    {
        var row = new FrameRowViewModel(
            Split("a.fits"), Columns(), TimeZoneInfo.Utc, use24Hour: true, GradingBaseline.Session, axes: axes);

        Assert.Equal(score, row.RowScore!.Value, 9);
        Assert.Equal(band, row.ScoreBand);
        Assert.Equal(band == QualityBand.Reject, row.IsScoreReject);
        Assert.Equal(band == QualityBand.Watch, row.IsScoreWatch);
        Assert.Equal(band is QualityBand.Better or QualityBand.Neutral, row.IsScoreGood);
    }

    [Fact]
    public void ApplyGradeAxes_MovesTheScoreAndItsCell_AndLeavesTheGradedCellsAlone()
    {
        var row = Row(Split("a.fits"));
        var hfrCell = row.HfrCell;
        var starsCell = row.DetectedStarsCell;
        Assert.True(row.IsScoreReject);
        Assert.Equal("25", row.ScoreText);

        row.ApplyGradeAxes(GradeAxes.Stars);

        Assert.Equal(50d, row.RowScore!.Value, 9);
        Assert.Equal(QualityBand.Neutral, row.ScoreBand);
        Assert.False(row.IsScoreReject);
        Assert.True(row.IsScoreGood);
        Assert.Equal("50", row.ScoreText);
        Assert.Equal(50d, row.ScoreValue, 9);

        // The per-cell ink is each metric's own deviation and does not follow the selection: the
        // HFR cell is still a reject cell on a row that now scores good.
        Assert.Same(hfrCell, row.HfrCell);
        Assert.Same(starsCell, row.DetectedStarsCell);
        Assert.Equal(QualityBand.Reject, row.HfrCell.Band);

        // And the baseline flip keeps the axes the row was last given.
        row.ApplyBaseline(GradingBaseline.Session);
        Assert.Equal(50d, row.RowScore!.Value, 9);
    }

    /// <summary>Excluding an axis is that axis being null, so a frame graded on nothing else has
    /// no score at all: it is ungraded, not good and not reject.</summary>
    [Fact]
    public void AFrameWhoseOnlyGradedAxisIsExcluded_IsUngraded()
    {
        var starsOnly = Frame(detectedStars: 900, grading: Grading(detectedStars: Grade(3d, 1100d)));
        var row = Row(starsOnly);
        Assert.True(row.IsScoreReject);

        row.ApplyGradeAxes(GradeAxes.Hfr | GradeAxes.Eccentricity);

        Assert.Null(row.RowScore);
        Assert.Null(row.ScoreBand);
        Assert.False(row.HasScore);
        Assert.False(row.IsScoreGood || row.IsScoreWatch || row.IsScoreReject);
        Assert.Equal(MetricText.Missing, row.ScoreText);

        var harness = TableHarness.Create([starsOnly], new TargetPageSettings { GradeAxes = "hfr,eccentricity" });
        Assert.Equal(1, harness.Table.UngradedCount);
        Assert.Equal(0, harness.Table.RejectCount);
        Assert.False(harness.Table.HasMeanScore);
    }

    [Fact]
    public void TheTally_RecomputesWhenTheDefaultAxesChange()
    {
        var harness = TableHarness.Create([Split("a.fits"), Split("b.fits"), Scored(0d, "c.fits")]);
        var raised = new List<string>();
        harness.Table.PropertyChanged += (_, e) => raised.Add(e.PropertyName ?? "");

        Assert.Equal(2, harness.Table.RejectCount);
        Assert.Equal(1, harness.Table.GoodCount);

        harness.TargetPage.DefaultGradeAxes = GradeAxes.Stars;

        Assert.Equal(0, harness.Table.RejectCount);
        Assert.Equal(3, harness.Table.GoodCount);
        Assert.Equal(50d, harness.Table.MeanScore!.Value, 9);
        Assert.All(harness.Table.Rows, row => Assert.True(row.IsScoreGood));
        Assert.Contains(nameof(FrameTableViewModel.TallyText), raised);
        Assert.Contains(nameof(FrameTableViewModel.MeanScoreText), raised);

        harness.TargetPage.DefaultGradeAxes = GradeAxes.All;

        Assert.Equal(2, harness.Table.RejectCount);
        Assert.Equal(1, harness.Table.GoodCount);
    }

    [Fact]
    public void TheTally_FollowsAxes_OverTheLoadedNight_NotTheFilteredRows()
    {
        // The re-score walks capture order, so a row the outlier filter hides comes back scored
        // by the new axes.
        var harness = TableHarness.Create([Split("hidden.fits"), Split("flagged.fits") with { IsHfrOutlier = true }]);
        harness.Table.SetOutlierFilter(FrameOutlierFilter.Hfr);
        Assert.Single(harness.Table.Rows);

        harness.TargetPage.DefaultGradeAxes = GradeAxes.Stars;

        Assert.Equal(2, harness.Table.GoodCount);
        harness.Table.SetOutlierFilter(FrameOutlierFilter.None);
        Assert.All(harness.Table.Rows, row => Assert.True(row.IsScoreGood));
    }

    [Fact]
    public void ANightsOwnAxes_BeatTheDefault_AndUseDefaultRestoresIt()
    {
        var harness = TableHarness.Create([Split("a.fits")], groupKey: Group, nights: OneNight(NightA, 1));
        Assert.Equal(1, harness.Table.RejectCount);

        harness.TargetPage.SetNightGradeAxes(Group, NightA, GradeAxes.Stars);

        Assert.Equal(1, harness.Table.GoodCount);
        Assert.Equal(0, harness.Table.RejectCount);
        Assert.Equal(GradeAxes.All, harness.TargetPage.DefaultGradeAxes);
        Assert.True(harness.TargetPage.HasNightGradeAxes(Group, NightA, stored: null));

        // Back to the default, which is still all three.
        harness.TargetPage.SetNightGradeAxes(Group, NightA, null);

        Assert.Equal(1, harness.Table.RejectCount);
        Assert.Equal(0, harness.Table.GoodCount);
        Assert.False(harness.TargetPage.HasNightGradeAxes(Group, NightA, stored: null));
    }

    [Fact]
    public void ADefaultChange_RegradesANightWithoutItsOwnAxes_AndLeavesAnOverriddenNightAlone()
    {
        var harness = TableHarness.Create([Split("a.fits")], groupKey: Group, nights: OneNight(NightA, 1));
        using var other = harness.AnotherTable([Split("b.fits")], Group, OneNight(NightB, 1));
        harness.TargetPage.SetNightGradeAxes(Group, NightA, GradeAxes.Hfr);
        Assert.Equal(1, harness.Table.RejectCount);
        Assert.Equal(1, other.RejectCount);

        harness.TargetPage.DefaultGradeAxes = GradeAxes.Stars;

        // Night B follows the default; night A keeps the selection it was given.
        Assert.Equal(1, other.GoodCount);
        Assert.Equal(0, other.RejectCount);
        Assert.Equal(1, harness.Table.RejectCount);
        Assert.Equal(0, harness.Table.GoodCount);

        // A selection equal to the default is still the night's own: it stays when the default
        // moves on.
        harness.TargetPage.SetNightGradeAxes(Group, NightB, GradeAxes.Stars);
        harness.TargetPage.DefaultGradeAxes = GradeAxes.Hfr | GradeAxes.Eccentricity;
        Assert.Equal(1, other.GoodCount);
    }

    [Fact]
    public void ANightsOwnAxes_AreKeyedOnTheGroupAndTheNight()
    {
        // Red if an override reaches the same date of another target, or another date of the
        // same target.
        var harness = TableHarness.Create([Split("a.fits")], groupKey: Group, nights: OneNight(NightA, 1));
        using var otherNight = harness.AnotherTable([Split("b.fits")], Group, OneNight(NightB, 1));
        using var otherGroup = harness.AnotherTable(
            [Split("c.fits")], "30000000-0000-0000-0000-000000000000", OneNight(NightA, 1));

        harness.TargetPage.SetNightGradeAxes(Group, NightA, GradeAxes.Stars);

        Assert.Equal(1, harness.Table.GoodCount);
        Assert.Equal(1, otherNight.RejectCount);
        Assert.Equal(1, otherGroup.RejectCount);
    }

    [Fact]
    public void ATableIsBuiltOnTheStoredAxes_AndASelectionMadeInThisProcessOutranksThem()
    {
        var stored = new Dictionary<DateOnly, GradeAxes> { [NightA] = GradeAxes.Stars };
        var harness = TableHarness.Create(
            [Split("a.fits")], groupKey: Group, nights: OneNight(NightA, 1), storedGradeAxes: stored);

        // The detail's own row: good from the first render, with no toggle.
        Assert.Equal(1, harness.Table.GoodCount);

        // Returned to the default here, and a table rebuilt from the same, now stale, detail
        // must not bring the stored selection back.
        harness.TargetPage.SetNightGradeAxes(Group, NightA, null);
        Assert.Equal(1, harness.Table.RejectCount);
        using var rebuilt = harness.AnotherTable([Split("a.fits")], Group, OneNight(NightA, 1), stored);
        Assert.Equal(1, rebuilt.RejectCount);

        harness.TargetPage.SetNightGradeAxes(Group, NightA, GradeAxes.Hfr | GradeAxes.Stars);
        using var again = harness.AnotherTable([Split("a.fits")], Group, OneNight(NightA, 1), stored);
        Assert.Equal(1, again.WatchCount);
    }

    [Fact]
    public void AMergedTable_GradesEachRowByItsOwnNightsAxes()
    {
        // Two nights in one table, as the merged review card builds it: each frame carries its
        // own night.
        IReadOnlyList<DateOnly> spans = [NightA, NightA, NightB];
        var stored = new Dictionary<DateOnly, GradeAxes> { [NightB] = GradeAxes.Stars };
        var harness = TableHarness.Create(
            [Split("a1.fits"), Split("a2.fits"), Split("b1.fits")],
            groupKey: Group,
            nights: spans,
            storedGradeAxes: stored);

        Assert.Equal([true, true, false], harness.Table.Rows.Select(row => row.IsScoreReject));
        Assert.Equal(2, harness.Table.RejectCount);
        Assert.Equal(1, harness.Table.GoodCount);

        // Night A narrowed from its own pane: its two rows move and night B's does not.
        harness.TargetPage.SetNightGradeAxes(Group, NightA, GradeAxes.Stars | GradeAxes.Hfr);

        Assert.Equal([true, true, false], harness.Table.Rows.Select(row => row.IsScoreWatch));
        Assert.Equal(2, harness.Table.WatchCount);
        Assert.Equal(1, harness.Table.GoodCount);

        // The default moves night A's rows nowhere now, and night B's neither: both carry their own.
        harness.TargetPage.DefaultGradeAxes = GradeAxes.Eccentricity;
        Assert.Equal(2, harness.Table.WatchCount);
        Assert.Equal(1, harness.Table.GoodCount);
    }

    [Fact]
    public void ATableBuiltWithNoNights_GradesByTheDefault()
    {
        var harness = TableHarness.Create([Split("a.fits")], new TargetPageSettings { GradeAxes = "stars" });

        Assert.Equal(1, harness.Table.GoodCount);
    }

    [Fact]
    public void ADisposedTable_NoLongerFollowsTheAxes()
    {
        var harness = TableHarness.Create([Split("a.fits")], groupKey: Group, nights: OneNight(NightA, 1));
        harness.Table.Dispose();

        harness.TargetPage.DefaultGradeAxes = GradeAxes.Stars;
        harness.TargetPage.SetNightGradeAxes(Group, NightA, GradeAxes.Stars);

        Assert.Equal(1, harness.Table.RejectCount);
    }

    // ---- the axes' persistence ----------------------------------------------------------

    [Fact]
    public void SetDefaultGradeAxes_WritesTheDisplayDocument_AndNothingElseOfIt()
    {
        var harness = TableHarness.Create([Scored(0d, "a.fits")], new TargetPageSettings { GradingBaseline = "rig" });

        harness.TargetPage.DefaultGradeAxes = GradeAxes.Hfr | GradeAxes.Eccentricity;

        Assert.Single(harness.Writes);
        Assert.Equal("hfr,eccentricity", harness.Display.TargetPage.GradeAxes);

        // The write is applied to the document as loaded, so a key changed elsewhere survives it.
        var elsewhere = new DisplaySettings { TargetPage = new TargetPageSettings { FrameListMode = "bad" } };
        Assert.Equal("bad", harness.Writes[0](elsewhere).TargetPage.FrameListMode);
        Assert.Equal("hfr,eccentricity", harness.Writes[0](elsewhere).TargetPage.GradeAxes);

        // The same value again is no change and no write; an empty selection is ignored.
        harness.TargetPage.DefaultGradeAxes = GradeAxes.Hfr | GradeAxes.Eccentricity;
        harness.TargetPage.DefaultGradeAxes = GradeAxes.None;
        Assert.Single(harness.Writes);
        Assert.Equal(GradeAxes.Hfr | GradeAxes.Eccentricity, harness.TargetPage.DefaultGradeAxes);

        // The default is the profile's alone: no night row is written for it.
        harness.SettleNightSaves();
        Assert.Empty(harness.NightSaves);
    }

    [Theory]
    [InlineData("stars,hfr,eccentricity", GradeAxes.All)]
    [InlineData("hfr", GradeAxes.Hfr)]
    [InlineData("Eccentricity , STARS", GradeAxes.Stars | GradeAxes.Eccentricity)]
    [InlineData("", GradeAxes.All)]
    [InlineData("sideways", GradeAxes.All)]
    public void TheDefaultAxes_AreSeededFromTheStoredKey_AndJunkReadsAsAllThree(string stored, GradeAxes expected)
        => Assert.Equal(expected, new TargetPageState(new TargetPageSettings { GradeAxes = stored }).DefaultGradeAxes);

    [Fact]
    public void AFreshProfile_GradesByAllThreeAxes()
        => Assert.Equal(GradeAxes.All, new TargetPageState().DefaultGradeAxes);

    [Fact]
    public void SettingANightsAxes_CallsTheSaveDelegate_InOrder_AndNullForUseDefault()
    {
        var harness = TableHarness.Create([Split("a.fits")], groupKey: Group, nights: OneNight(NightA, 1));

        harness.TargetPage.SetNightGradeAxes(Group, NightA, GradeAxes.Hfr | GradeAxes.Eccentricity);
        harness.TargetPage.SetNightGradeAxes(Group, NightB, GradeAxes.Stars);
        harness.TargetPage.SetNightGradeAxes(Group, NightA, null);
        harness.SettleNightSaves();

        Assert.Equal(
            [
                (Guid.Parse(Group), NightA, "hfr,eccentricity"),
                (Guid.Parse(Group), NightB, "stars"),
                (Guid.Parse(Group), NightA, (string?)null),
            ],
            harness.NightSaves);

        // A night's selection is not the display document's business.
        Assert.Empty(harness.Writes);
    }

    [Fact]
    public void AnUnresolvedGroupsAxes_AreKeptInTheProcess_AndWrittenNowhere()
    {
        const string unresolved = "obj:Sh2-155";
        var harness = TableHarness.Create([Split("a.fits")], groupKey: unresolved, nights: OneNight(NightA, 1));

        harness.TargetPage.SetNightGradeAxes(unresolved, NightA, GradeAxes.Stars);
        harness.SettleNightSaves();

        Assert.Empty(harness.NightSaves);
        Assert.Equal(1, harness.Table.GoodCount);
    }

    [Fact]
    public void AnEmptyNightSelection_IsIgnored()
    {
        var harness = TableHarness.Create([Split("a.fits")], groupKey: Group, nights: OneNight(NightA, 1));
        var raised = 0;
        harness.TargetPage.GradeAxesChanged += () => raised++;

        harness.TargetPage.SetNightGradeAxes(Group, NightA, GradeAxes.None);
        harness.SettleNightSaves();

        Assert.Equal(0, raised);
        Assert.Empty(harness.NightSaves);
        Assert.False(harness.TargetPage.TryGetNightGradeAxes(Group, NightA, out _));
        Assert.Equal(1, harness.Table.RejectCount);
    }

    [Fact]
    public async Task AFailedNightWrite_LeavesTheSelectionOnScreen_AndTheNextWriteStillRuns()
    {
        var saves = new List<string?>();
        var holder = new TargetPageState(
            saveNightGradeAxes: (_, _, axes) =>
            {
                lock (saves)
                {
                    saves.Add(axes);
                }

                if (axes == "stars")
                {
                    throw new InvalidOperationException("the database is locked");
                }
            });

        holder.SetNightGradeAxes(Group, NightA, GradeAxes.Stars);
        holder.SetNightGradeAxes(Group, NightA, GradeAxes.Hfr);
        await holder.PendingNightGradeAxes;

        Assert.Equal(["stars", "hfr"], saves);
        Assert.False(holder.PendingNightGradeAxes.IsFaulted);
        Assert.Equal(GradeAxes.Hfr, holder.EffectiveGradeAxes(Group, NightA, stored: null));
    }
}
