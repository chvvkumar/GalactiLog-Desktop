using GalactiLog.App.ViewModels.TargetDetail;
using GalactiLog.Core.Metrics;
using GalactiLog.Core.Settings;
using Xunit;
using Cards = GalactiLog.App.Tests.TestSupport.SessionCardViewModelTestFactory;
using Page = GalactiLog.App.Tests.TestSupport.TargetDetailViewModelTestFactory;

namespace GalactiLog.App.Tests.ViewModels;

/// <summary>
/// The night card's side of the grade axes: the three boxes of the frames toolbar's "Grade by"
/// flyout, the rule that the last axis cannot be removed, "Use default", and what the button says
/// without being opened. Plain xunit facts over the card and the process-wide holder.
/// </summary>
public class SessionCardGradeAxesTests
{
    private static Cards.Harness Loaded(
        TargetPageSettings? stored = null,
        GradeAxes? storedForNight = null,
        string? groupKey = null,
        TargetPageState? targetPage = null,
        DateOnly? night = null)
    {
        var date = night ?? Page.LastSession;
        var detail = Cards.PopulatedDetail(sessionDate: date);
        if (storedForNight is { } axes)
        {
            detail = detail with { GradeAxesByNight = new Dictionary<DateOnly, GradeAxes> { [date] = axes } };
        }

        var harness = Cards.Create(
            overview: Page.Session(date),
            detail: detail,
            display: new DisplaySettings { TargetPage = stored ?? new TargetPageSettings() },
            groupKey: groupKey,
            targetPage: targetPage);
        harness.Card.IsExpanded = true;
        harness.Settle();
        return harness;
    }

    private static (bool Stars, bool Hfr, bool Eccentricity) Boxes(SessionCardViewModel card)
        => (card.GradeByStars, card.GradeByHfr, card.GradeByEccentricity);

    private static (bool Stars, bool Hfr, bool Eccentricity) Enabled(SessionCardViewModel card)
        => (card.CanToggleGradeByStars, card.CanToggleGradeByHfr, card.CanToggleGradeByEccentricity);

    [Fact]
    public void AFreshNight_IsGradedByAllThree_AndSaysSoPlainly()
    {
        using var harness = Loaded();
        var card = harness.Card;

        Assert.Equal(GradeAxes.All, card.GradeAxes);
        Assert.Equal((true, true, true), Boxes(card));
        Assert.Equal((true, true, true), Enabled(card));
        Assert.True(card.CanEditGradeAxes);
        Assert.False(card.HasGradeAxesOverride);
        Assert.False(card.IsGradeAxesNarrowed);
        Assert.Equal("Grade by", card.GradeAxesLabel);
        Assert.Equal(
            "Frames are scored by star count, HFR and eccentricity. This is the default from Settings.",
            card.GradeAxesTip);
        Assert.Equal("Applies to this night only. The default is in Settings, Display.", card.GradeAxesCaption);
    }

    [Fact]
    public void TogglingAnAxis_GivesTheNightItsOwnSelection_AndTheButtonNamesIt()
    {
        using var harness = Loaded();
        var card = harness.Card;
        var raised = new List<string>();
        card.PropertyChanged += (_, e) => raised.Add(e.PropertyName ?? "");

        card.ToggleGradeAxisCommand.Execute(GradeAxes.Stars);

        Assert.Equal(GradeAxes.Hfr | GradeAxes.Eccentricity, card.GradeAxes);
        Assert.Equal((false, true, true), Boxes(card));
        Assert.True(card.HasGradeAxesOverride);
        Assert.True(card.IsGradeAxesNarrowed);
        Assert.Equal("Grade by: HFR, Ecc", card.GradeAxesLabel);
        Assert.Equal(
            "Frames are scored by HFR and eccentricity. This night overrides the default.",
            card.GradeAxesTip);

        // The default is untouched: the selection is this night's.
        Assert.Equal(GradeAxes.All, harness.TargetPage.DefaultGradeAxes);
        Assert.Empty(harness.DisplayWrites);
        Assert.True(harness.TargetPage.TryGetNightGradeAxes(Page.ResolvedGroupKey, Page.LastSession, out var set));
        Assert.Equal(GradeAxes.Hfr | GradeAxes.Eccentricity, set);

        // Every projection the button and the flyout bind was raised.
        foreach (var name in new[]
        {
            nameof(SessionCardViewModel.GradeByStars), nameof(SessionCardViewModel.GradeByHfr),
            nameof(SessionCardViewModel.GradeByEccentricity), nameof(SessionCardViewModel.CanToggleGradeByStars),
            nameof(SessionCardViewModel.CanToggleGradeByHfr), nameof(SessionCardViewModel.CanToggleGradeByEccentricity),
            nameof(SessionCardViewModel.HasGradeAxesOverride), nameof(SessionCardViewModel.IsGradeAxesNarrowed),
            nameof(SessionCardViewModel.GradeAxesLabel), nameof(SessionCardViewModel.GradeAxesTip),
        })
        {
            Assert.Contains(name, raised);
        }

        // And an axis toggles back on.
        card.ToggleGradeAxisCommand.Execute(GradeAxes.Stars);
        Assert.Equal((true, true, true), Boxes(card));
    }

    [Theory]
    [InlineData(GradeAxes.Stars, "Grade by: Stars", "star count")]
    [InlineData(GradeAxes.Hfr, "Grade by: HFR", "HFR")]
    [InlineData(GradeAxes.Eccentricity, "Grade by: Ecc", "eccentricity")]
    [InlineData(GradeAxes.Stars | GradeAxes.Hfr, "Grade by: Stars, HFR", "star count and HFR")]
    [InlineData(GradeAxes.Stars | GradeAxes.Eccentricity, "Grade by: Stars, Ecc", "star count and eccentricity")]
    public void TheButton_NamesTheAxesInUse_InOneFixedOrder(GradeAxes axes, string label, string named)
    {
        using var harness = Loaded(storedForNight: axes);

        Assert.Equal(label, harness.Card.GradeAxesLabel);
        Assert.Equal($"Frames are scored by {named}. This night overrides the default.", harness.Card.GradeAxesTip);
    }

    /// <summary>The last axis is disabled, not refused: a box flips its own check before its
    /// command runs and a one-way binding does not push an unchanged value back, so a refused
    /// click would leave the box reading unchecked over a score that still uses it.</summary>
    [Fact]
    public void TheLastAxis_CannotBeRemoved()
    {
        using var harness = Loaded();
        var card = harness.Card;

        card.ToggleGradeAxisCommand.Execute(GradeAxes.Stars);
        Assert.Equal((true, true, true), Enabled(card));
        card.ToggleGradeAxisCommand.Execute(GradeAxes.Hfr);

        Assert.Equal((false, false, true), Boxes(card));
        Assert.Equal((true, true, false), Enabled(card));

        // RelayCommand.Execute ignores CanExecute and a box's IsEnabled, so the rule is in the
        // command's body too: executed directly, it changes nothing.
        card.ToggleGradeAxisCommand.Execute(GradeAxes.Eccentricity);

        Assert.Equal(GradeAxes.Eccentricity, card.GradeAxes);
        Assert.Equal((false, false, true), Boxes(card));

        // Another axis comes back on, and the last one is free again.
        card.ToggleGradeAxisCommand.Execute(GradeAxes.Stars);
        Assert.Equal((true, true, true), Enabled(card));
    }

    [Fact]
    public void UseDefault_ClearsTheNightsSelection()
    {
        using var harness = Loaded(new TargetPageSettings { GradeAxes = "stars,hfr" });
        var card = harness.Card;
        Assert.Equal((true, true, false), Boxes(card));
        Assert.False(card.HasGradeAxesOverride);

        card.ToggleGradeAxisCommand.Execute(GradeAxes.Hfr);
        Assert.Equal((true, false, false), Boxes(card));
        Assert.True(card.HasGradeAxesOverride);

        card.UseDefaultGradeAxesCommand.Execute(null);

        Assert.Equal((true, true, false), Boxes(card));
        Assert.False(card.HasGradeAxesOverride);
        Assert.Equal(
            "Frames are scored by star count and HFR. This is the default from Settings.",
            card.GradeAxesTip);
        Assert.True(harness.TargetPage.TryGetNightGradeAxes(Page.ResolvedGroupKey, Page.LastSession, out var set));
        Assert.Null(set);
    }

    [Fact]
    public void ASelectionEqualToTheDefault_IsStillTheNightsOwn_UntilUseDefault()
    {
        using var harness = Loaded();
        var card = harness.Card;

        card.ToggleGradeAxisCommand.Execute(GradeAxes.Stars);
        card.ToggleGradeAxisCommand.Execute(GradeAxes.Stars);

        Assert.Equal(GradeAxes.All, card.GradeAxes);
        Assert.True(card.HasGradeAxesOverride);
        Assert.False(card.IsGradeAxesNarrowed);
        Assert.Equal("Grade by", card.GradeAxesLabel);
        Assert.Contains("This night overrides the default.", card.GradeAxesTip, StringComparison.Ordinal);

        // It does not follow the default while it is the night's own.
        harness.TargetPage.DefaultGradeAxes = GradeAxes.Hfr;
        Assert.Equal(GradeAxes.All, card.GradeAxes);

        card.UseDefaultGradeAxesCommand.Execute(null);
        Assert.Equal(GradeAxes.Hfr, card.GradeAxes);
        Assert.False(card.HasGradeAxesOverride);
    }

    [Fact]
    public void ANightWithNoSelection_FollowsTheDefault_AndRepaintsWhenItMoves()
    {
        using var harness = Loaded();
        var raised = new List<string>();
        harness.Card.PropertyChanged += (_, e) => raised.Add(e.PropertyName ?? "");

        harness.TargetPage.DefaultGradeAxes = GradeAxes.Eccentricity;

        Assert.Equal((false, false, true), Boxes(harness.Card));
        Assert.Equal((true, true, false), Enabled(harness.Card));
        Assert.False(harness.Card.HasGradeAxesOverride);
        Assert.Equal("Grade by: Ecc", harness.Card.GradeAxesLabel);
        Assert.Contains(nameof(SessionCardViewModel.GradeAxesLabel), raised);
        Assert.Contains(nameof(SessionCardViewModel.GradeByStars), raised);
    }

    [Fact]
    public void TheStoredSelection_ArrivesWithTheDetail()
    {
        var detail = Cards.PopulatedDetail() with
        {
            GradeAxesByNight = new Dictionary<DateOnly, GradeAxes> { [Page.LastSession] = GradeAxes.Hfr },
        };
        using var harness = Cards.Create(detail: detail);
        var card = harness.Card;

        // Before the night is loaded the stored selection is unknown, so the control shows the
        // default and takes no edit: a toggle now would start from the wrong selection.
        Assert.Equal(GradeAxes.All, card.GradeAxes);
        Assert.False(card.CanEditGradeAxes);
        Assert.Equal((false, false, false), Enabled(card));
        card.ToggleGradeAxisCommand.Execute(GradeAxes.Stars);
        card.UseDefaultGradeAxesCommand.Execute(null);
        Assert.False(harness.TargetPage.TryGetNightGradeAxes(Page.ResolvedGroupKey, Page.LastSession, out _));

        var raised = new List<string>();
        card.PropertyChanged += (_, e) => raised.Add(e.PropertyName ?? "");
        card.IsExpanded = true;
        harness.Settle();

        Assert.Equal(GradeAxes.Hfr, card.GradeAxes);
        Assert.True(card.CanEditGradeAxes);
        Assert.True(card.HasGradeAxesOverride);
        Assert.Equal((true, false, true), Enabled(card));
        Assert.Equal("Grade by: HFR", card.GradeAxesLabel);
        Assert.Contains(nameof(SessionCardViewModel.GradeAxesLabel), raised);
        Assert.Contains(nameof(SessionCardViewModel.CanToggleGradeByStars), raised);

        // A toggle starts from the stored selection, not from the default.
        card.ToggleGradeAxisCommand.Execute(GradeAxes.Stars);
        Assert.Equal(GradeAxes.Stars | GradeAxes.Hfr, card.GradeAxes);
    }

    [Fact]
    public void TwoNightsOfOnePage_KeepTheirSelectionsApart()
    {
        var holder = new TargetPageState();
        using var last = Loaded(targetPage: holder);
        using var first = Loaded(targetPage: holder, night: Page.FirstSession);

        last.Card.ToggleGradeAxisCommand.Execute(GradeAxes.Stars);

        Assert.Equal(GradeAxes.Hfr | GradeAxes.Eccentricity, last.Card.GradeAxes);
        Assert.Equal(GradeAxes.All, first.Card.GradeAxes);
        Assert.False(first.Card.HasGradeAxesOverride);
    }

    [Fact]
    public void AnUnresolvedGroup_UsesTheDefault_AndTheControlIsOff()
    {
        using var harness = Loaded(new TargetPageSettings { GradeAxes = "hfr" }, groupKey: Page.UnresolvedGroupKey);
        var card = harness.Card;

        Assert.False(card.CanEditGradeAxes);
        Assert.False(card.HasGradeAxesOverride);
        Assert.Equal(GradeAxes.Hfr, card.GradeAxes);
        Assert.Equal((false, false, false), Enabled(card));
        Assert.Equal("Grade by: HFR", card.GradeAxesLabel);
        Assert.Equal(
            "Frames are scored by HFR. This is the default from Settings; this target is unresolved, so a night cannot have its own.",
            card.GradeAxesTip);
        Assert.Equal("An unresolved target uses the default from Settings, Display.", card.GradeAxesCaption);

        // Executed directly, neither command records anything.
        card.ToggleGradeAxisCommand.Execute(GradeAxes.Stars);
        card.UseDefaultGradeAxesCommand.Execute(null);
        Assert.False(harness.TargetPage.TryGetNightGradeAxes(Page.UnresolvedGroupKey, Page.LastSession, out _));
        Assert.Equal(GradeAxes.Hfr, card.GradeAxes);
    }

    [Fact]
    public void AMergedCard_IsNotEditable_AndSaysEachNightKeepsItsOwn()
    {
        var holder = new TargetPageState();
        holder.SetNightGradeAxes(Page.ResolvedGroupKey, Page.FirstSession, GradeAxes.Stars);
        using var harness = Cards.Create(
            overview: Page.Session(Page.FirstSession),
            detail: Cards.PopulatedDetail(sessionDate: Page.FirstSession),
            targetPage: holder,
            nights: [Page.FirstSession, Page.LastSession]);
        harness.Card.IsExpanded = true;
        harness.Settle();
        var card = harness.Card;

        Assert.True(card.IsMerged);
        Assert.False(card.CanEditGradeAxes);
        Assert.False(card.HasGradeAxesOverride);
        Assert.Equal((false, false, false), Enabled(card));

        // The boxes show the default, not the first member's selection: the rows follow their
        // own nights and no one selection describes them.
        Assert.Equal(GradeAxes.All, card.GradeAxes);
        Assert.Equal(
            "Each night in this review is scored by its own axes. Select one night to change its axes.",
            card.GradeAxesTip);
        Assert.Equal("Each night in a merged review keeps its own axes.", card.GradeAxesCaption);

        card.ToggleGradeAxisCommand.Execute(GradeAxes.Hfr);
        Assert.True(holder.TryGetNightGradeAxes(Page.ResolvedGroupKey, Page.FirstSession, out var set));
        Assert.Equal(GradeAxes.Stars, set);
    }

    [Fact]
    public void ADisposedCard_NoLongerFollowsTheHolder()
    {
        var harness = Loaded();
        var raised = new List<string>();
        harness.Card.PropertyChanged += (_, e) => raised.Add(e.PropertyName ?? "");
        harness.Card.Dispose();
        raised.Clear();

        harness.TargetPage.DefaultGradeAxes = GradeAxes.Hfr;

        Assert.DoesNotContain(nameof(SessionCardViewModel.GradeAxesLabel), raised);
    }
}
