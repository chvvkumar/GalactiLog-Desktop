using GalactiLog.App.Services;
using Xunit;

namespace GalactiLog.App.Tests.Services;

// The two small ports of the local API: thumbnails and the notes feed.
public class ApiPortsTests
{
    [Fact]
    public void Thumbnails_ReturnTheCachesBytesForAStoredPath()
    {
        var asked = new List<string>();
        var source = new ApiThumbnailSource(path =>
        {
            asked.Add(path);
            return [1, 2, 3];
        });

        Assert.Equal(new byte[] { 1, 2, 3 }, source.ReadBytes("frames/abc.jpg"));
        Assert.Equal(new[] { "frames/abc.jpg" }, asked);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Thumbnails_ABlankPath_IsNull_AndNeverReachesTheCache(string path)
    {
        var source = new ApiThumbnailSource(_ => throw new InvalidOperationException("must not be called"));

        Assert.Null(source.ReadBytes(path));
    }

    [Fact]
    public void Thumbnails_AMissingFile_IsNull()
    {
        var source = new ApiThumbnailSource(_ => null);

        Assert.Null(source.ReadBytes("frames/gone.jpg"));
    }

    [Fact]
    public void Thumbnails_AFileThatCannotBeRead_IsNull_NotAnException()
    {
        var source = new ApiThumbnailSource(_ => throw new IOException("in use"));

        Assert.Null(source.ReadBytes("frames/locked.jpg"));
    }

    [Fact]
    public void NotesFeed_RaisesEachChangeThroughThePost_WithItsKey()
    {
        var posted = new Queue<Action>();
        var feed = new ApiNotesFeed(posted.Enqueue);
        var targets = new List<Guid>();
        var nights = new List<(Guid, DateOnly)>();
        feed.TargetNotesWritten += targets.Add;
        feed.SessionNotesWritten += (target, date) => nights.Add((target, date));
        var id = Guid.NewGuid();

        feed.TargetNotesChanged(id);
        feed.SessionNotesChanged(id, new DateOnly(2026, 3, 1));

        // Nothing runs on the request thread.
        Assert.Empty(targets);
        Assert.Empty(nights);

        while (posted.Count > 0)
        {
            posted.Dequeue()();
        }

        Assert.Equal(new[] { id }, targets);
        Assert.Equal(new[] { (id, new DateOnly(2026, 3, 1)) }, nights);
    }

    [Fact]
    public void NotesFeed_ASubscriberThatThrows_DoesNotReachTheCaller()
    {
        var feed = new ApiNotesFeed(action => action());
        feed.TargetNotesWritten += _ => throw new InvalidOperationException("boom");

        feed.TargetNotesChanged(Guid.NewGuid());
    }

    [Fact]
    public void NotesFeed_APostThatThrows_DoesNotReachTheCaller()
    {
        var feed = new ApiNotesFeed(_ => throw new InvalidOperationException("no dispatcher"));

        feed.SessionNotesChanged(Guid.NewGuid(), new DateOnly(2026, 3, 1));
    }
}
