using GalactiLog.App.Services;
using GalactiLog.App.Tests.TestSupport;
using Xunit;
using Factory = GalactiLog.App.Tests.TestSupport.TargetDetailViewModelTestFactory;

namespace GalactiLog.App.Tests.ViewModels;

// A note written through the local API while its page is open. The rule: the API's text shows,
// except where the user has typing of their own that is not saved yet, which is kept.
public class TargetDetailApiNotesTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    private static ApiNotesFeed InlineFeed() => new(action => action());

    private static void Settle(Factory.Harness harness)
        => Assert.True(harness.ViewModel.PendingNotesRefresh.Wait(Budget), "The note re-read did not finish.");

    [Fact]
    public void ATargetNoteWrittenThroughTheApi_ShowsOnTheOpenPage_AndIsNotWrittenBack()
    {
        var stored = "an existing note";
        var feed = InlineFeed();
        using var harness = Factory.Create(
            get: _ => Factory.PopulatedDetail(Factory.PopulatedHeader(notes: stored)),
            apiNotes: feed).Settle();
        var cards = harness.ViewModel.Sessions.ToList();

        stored = "written by the API";
        feed.TargetNotesChanged(Factory.TargetId);
        Settle(harness);

        Assert.Equal("written by the API", harness.ViewModel.Notes.Text);
        Assert.False(harness.ViewModel.Notes.IsDirty);
        Assert.Empty(harness.NoteWrites);

        // Only the note was re-read: the page kept its cards.
        Assert.Equal(cards, harness.ViewModel.Sessions.ToList());
    }

    [Fact]
    public void ATargetNoteWrittenThroughTheApi_DoesNotClobberUnsavedTyping()
    {
        var stored = "an existing note";
        var feed = InlineFeed();
        using var harness = Factory.Create(
            get: _ => Factory.PopulatedDetail(Factory.PopulatedHeader(notes: stored)),
            apiNotes: feed).Settle();

        harness.ViewModel.Notes.Text = "the user is typing";
        stored = "written by the API";
        feed.TargetNotesChanged(Factory.TargetId);
        Settle(harness);

        Assert.Equal("the user is typing", harness.ViewModel.Notes.Text);

        // The user's own save follows, as it would have.
        harness.SettleNotes();
        Assert.Equal("the user is typing", Assert.Single(harness.NoteWrites).Notes);
    }

    [Fact]
    public void ANoteOfAnotherTarget_IsIgnored_WithoutARead()
    {
        var feed = InlineFeed();
        using var harness = Factory.Create(apiNotes: feed).Settle();
        var loads = harness.Loads;

        feed.TargetNotesChanged(Guid.NewGuid());
        feed.SessionNotesChanged(Guid.NewGuid(), Factory.LastSession);
        Settle(harness);

        Assert.Equal(loads, harness.Loads);
        Assert.Equal("an existing note", harness.ViewModel.Notes.Text);
    }

    [Fact]
    public void ASessionNoteWrittenThroughTheApi_ShowsOnThatNightsCard_AndOnNoOther()
    {
        var stored = "a session note";
        var feed = InlineFeed();
        using var harness = Factory.Create(
            nightDetail: date => SessionCardViewModelTestFactory.PopulatedDetail(
                date, notes: date == Factory.LastSession ? stored : "the other night"),
            apiNotes: feed).Settle();
        var night = harness.ViewModel.Sessions.Single(card => card.SessionDate == Factory.LastSession);
        var other = harness.ViewModel.Sessions.Single(card => card.SessionDate == Factory.FirstSession);
        night.IsExpanded = true;
        other.IsExpanded = true;
        harness.SettleCards();
        Assert.Equal("a session note", night.Notes!.Text);
        var detail = night.Detail;

        stored = "written by the API";
        feed.SessionNotesChanged(Factory.TargetId, Factory.LastSession);
        Settle(harness);

        Assert.Equal("written by the API", night.Notes.Text);
        Assert.Equal("the other night", other.Notes!.Text);
        Assert.Empty(harness.SessionNoteWrites);

        // The card kept what it had loaded.
        Assert.Same(detail, night.Detail);
    }

    [Fact]
    public void ASessionNoteWrittenThroughTheApi_DoesNotClobberUnsavedTyping()
    {
        var stored = "a session note";
        var feed = InlineFeed();
        using var harness = Factory.Create(
            nightDetail: date => SessionCardViewModelTestFactory.PopulatedDetail(date, notes: stored),
            apiNotes: feed).Settle();
        var night = harness.ViewModel.Sessions.Single(card => card.SessionDate == Factory.LastSession);
        night.IsExpanded = true;
        harness.SettleCards();

        night.Notes!.Text = "the user is typing";
        stored = "written by the API";
        feed.SessionNotesChanged(Factory.TargetId, Factory.LastSession);
        Settle(harness);

        Assert.Equal("the user is typing", night.Notes.Text);
        Assert.True(night.Notes.IsDirty);
    }

    [Fact]
    public void AClosedPage_NoLongerFollowsTheFeed()
    {
        var feed = InlineFeed();
        var harness = Factory.Create(apiNotes: feed).Settle();
        var loads = harness.Loads;
        harness.Dispose();

        feed.TargetNotesChanged(Factory.TargetId);
        feed.SessionNotesChanged(Factory.TargetId, Factory.LastSession);

        Assert.Equal(loads, harness.Loads);
    }
}
