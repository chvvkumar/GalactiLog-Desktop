using GalactiLog.Api.Ports;
using GalactiLog.Data;
using GalactiLog.Data.Repositories;
using Microsoft.Extensions.Logging;

namespace GalactiLog.Api.Services;

// The notes area: the two writes, through the repository the Target detail page saves with, so a
// note written here is stored exactly as one typed in the window.
//
// What an empty note is. Null, the empty string and text that is only whitespace all clear the
// note; anything else is stored as sent, untrimmed. Clearing a target's notes stores NULL, as
// the web does (the window itself stores the empty string when its box is emptied, and reads
// both as an empty box). Clearing a night's notes deletes its session_notes row, which is the
// repository's own rule and what keeps the window's notes indicator honest. The web clears on
// null and empty only and would store a whitespace-only note; the desktop's session rule already
// treats that as no note, and the two routes follow one rule here rather than one each.
//
// What is checked. The target must have a row, merged away or not, as on the web; the
// repository ignores an unknown id without a word, so the check comes first. The night is not
// checked: like the web, a note may be written for a night with no frames.
public sealed class NotesApi(
    DatabaseConnectionString database,
    IApiChangeNotifier changes,
    ILogger<NotesApi> logger) : INotesApi
{
    private readonly TargetWriteRepository _targets = new(database, logger);

    public Task UpdateTargetNotesAsync(Guid targetId, string? notes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        RequireTarget(targetId);

        _targets.SaveTargetNotes(targetId, Stored(notes));
        logger.LogInformation("A target's notes were written through the local API");
        Tell(() => changes.TargetNotesChanged(targetId));
        return Task.CompletedTask;
    }

    public Task UpdateSessionNotesAsync(Guid targetId, DateOnly date, string? notes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        RequireTarget(targetId);

        _targets.SaveSessionNotes(targetId, date, Stored(notes));
        logger.LogInformation("A night's notes were written through the local API");
        Tell(() => changes.SessionNotesChanged(targetId, date));
        return Task.CompletedTask;
    }

    private static string? Stored(string? notes) => string.IsNullOrWhiteSpace(notes) ? null : notes;

    private void RequireTarget(Guid targetId)
    {
        using var context = new GalactiLogContext(GalactiLogContextOptions.Create(database.Value));
        if (!context.Targets.Any(target => target.Id == targetId))
        {
            throw ApiException.NotFound("Target not found");
        }
    }

    // The port's contract is that an implementation does not throw. The write has committed by
    // now, so one that does anyway costs the window its refresh and never the caller its answer.
    private void Tell(Action notify)
    {
        try
        {
            notify();
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "The window could not be told about a notes change made through the local API");
        }
    }
}
