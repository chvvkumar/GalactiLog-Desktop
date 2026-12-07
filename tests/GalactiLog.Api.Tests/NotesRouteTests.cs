using System.Net;
using GalactiLog.Api.Tests.TestSupport;
using GalactiLog.Data.Tests;
using Microsoft.Extensions.Logging;
using Xunit;

namespace GalactiLog.Api.Tests;

// The notes area end to end, over a real library database: what each write stores, who may make
// it, and that the window is told exactly once per write that happened and never about one that
// did not. A failure here is a note lost, a note written by a read key, or a window showing
// stale text.
public class NotesRouteTests
{
    private static readonly DateOnly Night = new(2026, 3, 1);

    private static string TargetPath(Guid id) => $"/api/v1/targets/{id}/notes";

    private static string SessionPath(Guid id, string night = "2026-03-01") => $"/api/v1/targets/{id}/sessions/{night}/notes";

    private static string? TargetNotes(LibraryTestHost host, Guid id)
    {
        using var context = host.OpenContext();
        return context.Targets.Single(target => target.Id == id).Notes;
    }

    private static List<(DateOnly Date, string Notes)> SessionNotes(LibraryTestHost host, Guid id)
    {
        using var context = host.OpenContext();
        return [.. context.SessionNotes.Where(note => note.TargetId == id).AsEnumerable().Select(note => (note.SessionDate, note.Notes))];
    }

    [Fact]
    public async Task TargetNotes_AreStoredAsSent_AnsweredWithStatusOk_AndTheWindowIsToldOnce()
    {
        await using var host = await LibraryTestHost.StartAsync();
        var target = host.AddTarget("M 31");
        var other = host.AddTarget("M 33", row => row.Notes = "untouched");

        var response = await host.PutJsonAsync(TargetPath(target.Id), """{"notes":"  Needs more Hα.\nReshoot panel 2. "}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"status":"ok"}""", await response.Content.ReadAsStringAsync());
        Assert.Equal("  Needs more Hα.\nReshoot panel 2. ", TargetNotes(host, target.Id));
        Assert.Equal("untouched", TargetNotes(host, other.Id));
        Assert.Equal([(target.Id, (DateOnly?)null)], host.Changes.Calls);
    }

    [Fact]
    public async Task TargetNotes_AreReplaced_NotAppended()
    {
        await using var host = await LibraryTestHost.StartAsync();
        var target = host.AddTarget("M 31", row => row.Notes = "old");

        await host.PutJsonAsync(TargetPath(target.Id), """{"notes":"new"}""");

        Assert.Equal("new", TargetNotes(host, target.Id));
    }

    [Theory]
    [InlineData("""{"notes":""}""")]
    [InlineData("""{"notes":null}""")]
    [InlineData("{}")]
    [InlineData("""{"notes":" \n\t "}""")]
    public async Task AnEmptyTargetNote_ClearsItToNull_AndIsStillAWrite(string body)
    {
        await using var host = await LibraryTestHost.StartAsync();
        var target = host.AddTarget("M 31", row => row.Notes = "old");

        var response = await host.PutJsonAsync(TargetPath(target.Id), body);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(TargetNotes(host, target.Id));
        Assert.Single(host.Changes.Calls);
    }

    [Fact]
    public async Task SessionNotes_InsertThenUpdateOneRow_AndTheWindowIsToldOncePerWrite()
    {
        await using var host = await LibraryTestHost.StartAsync();
        var target = host.AddTarget("M 31");
        host.AddFrame(target.Id, Night);

        var first = await host.PutJsonAsync(SessionPath(target.Id), """{"notes":"Clouds after 2am"}""");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("""{"status":"ok"}""", await first.Content.ReadAsStringAsync());
        Assert.Equal([(Night, "Clouds after 2am")], SessionNotes(host, target.Id));
        Assert.Equal([(target.Id, (DateOnly?)Night)], host.Changes.Calls);

        await host.PutJsonAsync(SessionPath(target.Id), """{"notes":"Clear all night"}""");

        Assert.Equal([(Night, "Clear all night")], SessionNotes(host, target.Id));
        Assert.Equal(2, host.Changes.Calls.Count);
        Assert.Null(TargetNotes(host, target.Id));
    }

    [Fact]
    public async Task SessionNotes_ForANightWithNoFrames_AreStored_AsOnTheWeb()
    {
        await using var host = await LibraryTestHost.StartAsync();
        var target = host.AddTarget("M 31");

        var response = await host.PutJsonAsync(SessionPath(target.Id, "2026-07-15"), """{"notes":"Planned"}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([(new DateOnly(2026, 7, 15), "Planned")], SessionNotes(host, target.Id));
    }

    [Theory]
    [InlineData("""{"notes":""}""")]
    [InlineData("""{"notes":null}""")]
    [InlineData("""{"notes":"   "}""")]
    public async Task AnEmptySessionNote_DeletesTheRow_AndLeavesOtherNightsAlone(string body)
    {
        await using var host = await LibraryTestHost.StartAsync();
        var target = host.AddTarget("M 31");
        LibrarySeeder.AddSessionNote(host.ConnectionString, target.Id, Night, "old");
        LibrarySeeder.AddSessionNote(host.ConnectionString, target.Id, Night.AddDays(1), "kept");

        var response = await host.PutJsonAsync(SessionPath(target.Id), body);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([(Night.AddDays(1), "kept")], SessionNotes(host, target.Id));
        Assert.Equal([(target.Id, (DateOnly?)Night)], host.Changes.Calls);
    }

    [Fact]
    public async Task AnUnknownTarget_Is404TargetNotFound_NothingIsWritten_AndTheWindowIsNotTold()
    {
        await using var host = await LibraryTestHost.StartAsync();
        host.AddTarget("M 31");
        var unknown = Guid.NewGuid();

        var onTarget = await host.PutJsonAsync(TargetPath(unknown), """{"notes":"x"}""");
        var onSession = await host.PutJsonAsync(SessionPath(unknown), """{"notes":"x"}""");

        Assert.Equal(HttpStatusCode.NotFound, onTarget.StatusCode);
        Assert.Equal("Target not found", await ApiTestHost.DetailAsync(onTarget));
        Assert.Equal(HttpStatusCode.NotFound, onSession.StatusCode);
        Assert.Equal("Target not found", await ApiTestHost.DetailAsync(onSession));
        Assert.Empty(SessionNotes(host, unknown));
        Assert.Empty(host.Changes.Calls);
        Assert.DoesNotContain(host.Log.Entries, entry => entry.Level >= LogLevel.Error);
    }

    [Fact]
    public async Task AReadKey_Is403_NothingIsWritten_AndTheWindowIsNotTold()
    {
        await using var host = await LibraryTestHost.StartAsync();
        var target = host.AddTarget("M 31", row => row.Notes = "old");

        var onTarget = await host.PutJsonAsync(TargetPath(target.Id), """{"notes":"x"}""", ApiTestHost.ReadKey);
        var onSession = await host.PutJsonAsync(SessionPath(target.Id), """{"notes":"x"}""", ApiTestHost.ReadKey);
        var withNoKey = await host.PutJsonAsync(TargetPath(target.Id), """{"notes":"x"}""", key: null);

        Assert.Equal(HttpStatusCode.Forbidden, onTarget.StatusCode);
        Assert.Equal("Write access required", await ApiTestHost.DetailAsync(onTarget));
        Assert.Equal(HttpStatusCode.Forbidden, onSession.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, withNoKey.StatusCode);
        Assert.Equal("old", TargetNotes(host, target.Id));
        Assert.Empty(SessionNotes(host, target.Id));
        Assert.Empty(host.Changes.Calls);
    }

    [Theory]
    [InlineData("/api/v1/targets/{0}/notes", """{"notes": 5}""", 422)]
    [InlineData("/api/v1/targets/{0}/notes", "not json", 422)]
    [InlineData("/api/v1/targets/{0}/sessions/2026-03-01/notes", "[]", 422)]
    [InlineData("/api/v1/targets/{0}/sessions/2026-02-30/notes", """{"notes":"x"}""", 400)]
    [InlineData("/api/v1/targets/not-a-uuid/notes", """{"notes":"x"}""", 422)]
    public async Task ARequestThatIsRefused_WritesNothing_AndTheWindowIsNotTold(string path, string body, int expected)
    {
        await using var host = await LibraryTestHost.StartAsync();
        var target = host.AddTarget("M 31", row => row.Notes = "old");

        var response = await host.PutJsonAsync(string.Format(path, target.Id), body);

        Assert.Equal(expected, (int)response.StatusCode);
        Assert.Equal("old", TargetNotes(host, target.Id));
        Assert.Empty(SessionNotes(host, target.Id));
        Assert.Empty(host.Changes.Calls);
    }

    [Fact]
    public async Task ANotifierThatThrows_DoesNotFailAWriteThatAlreadyHappened()
    {
        await using var host = await LibraryTestHost.StartAsync();
        var target = host.AddTarget("M 31");
        host.Changes.Throw = true;

        var response = await host.PutJsonAsync(TargetPath(target.Id), """{"notes":"saved"}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("saved", TargetNotes(host, target.Id));
        Assert.Single(host.Changes.Calls);
        Assert.Contains(host.Log.Entries, entry => entry.Level == LogLevel.Warning && entry.Exception is InvalidOperationException);
    }

    [Fact]
    public async Task TheNoteText_NeverReachesTheLog()
    {
        await using var host = await LibraryTestHost.StartAsync();
        var target = host.AddTarget("M 31");

        await host.PutJsonAsync(TargetPath(target.Id), """{"notes":"private-words-7Q"}""");
        await host.PutJsonAsync(SessionPath(target.Id), """{"notes":"private-words-7Q"}""");

        Assert.DoesNotContain("private-words-7Q", host.Log.AllText, StringComparison.Ordinal);
    }
}
