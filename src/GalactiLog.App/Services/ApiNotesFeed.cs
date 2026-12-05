using GalactiLog.Api.Ports;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GalactiLog.App.Services;

/// <summary>
/// How a note written through the local API reaches the page that is showing it. The server
/// calls the two port methods on a request thread after its write has committed; each becomes
/// one event raised on the UI thread, naming the note that changed.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not the derived-data notification or a scan finish.</b> Both mean "everything a
/// page computed may be stale" and make every open page reload, dropping loaded session details
/// with it. One note changed, and the only thing that shows it is the notes box of that target
/// or that night, so the event carries the key and a page that is not showing it does nothing.
/// </para>
/// <para>
/// A subscriber re-reads the note through <c>AutosaveField.RefreshFromStoreAsync</c>, which is
/// where the rule lives: the API's write wins, except over text the user has typed and not yet
/// saved.
/// </para>
/// <para>
/// Already on the UI thread by the time a subscriber sees it, like
/// <c>ScanStatusService.ScanFinished</c>: do not post again. A target detail page is transient
/// and unsubscribes in its <c>Dispose</c>.
/// </para>
/// </remarks>
/// <param name="post">How to reach the UI thread. Defaults to <c>UiPost.Default</c>.</param>
public sealed class ApiNotesFeed(Action<Action>? post = null, ILogger? logger = null) : IApiChangeNotifier
{
    private readonly Action<Action> _post = post ?? UiPost.Default;
    private readonly ILogger _logger = logger ?? NullLogger.Instance;

    /// <summary>A target's notes were written or cleared. Raised on the UI thread.</summary>
    public event Action<Guid>? TargetNotesWritten;

    /// <summary>One night's notes for a target were written or cleared. Raised on the UI thread.
    /// </summary>
    public event Action<Guid, DateOnly>? SessionNotesWritten;

    /// <inheritdoc />
    public void TargetNotesChanged(Guid targetId)
        => Raise(() => TargetNotesWritten?.Invoke(targetId));

    /// <inheritdoc />
    public void SessionNotesChanged(Guid targetId, DateOnly sessionDate)
        => Raise(() => SessionNotesWritten?.Invoke(targetId, sessionDate));

    // The port's contract: return quickly and never throw, because the write has already
    // happened. The post returns at once, and a subscriber that throws is logged on the UI
    // thread rather than taking the dispatcher down.
    private void Raise(Action raise)
    {
        try
        {
            _post(() =>
            {
                try
                {
                    raise();
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "A page failed to refresh a note written through the local API");
                }
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "A note written through the local API could not be announced to the window");
        }
    }
}
