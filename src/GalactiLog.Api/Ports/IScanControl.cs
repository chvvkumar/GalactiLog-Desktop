namespace GalactiLog.Api.Ports;

/// <summary>
/// The scan as the API sees it. The App implements this over its scan coordinator; the API
/// project cannot reference the App, so the scan arrives as this port.
/// </summary>
/// <remarks>
/// Both members are called on a request thread of the API server, never on the UI thread, and
/// may be called concurrently. Neither may block on the UI thread or wait for a scan.
/// </remarks>
public interface IScanControl
{
    /// <summary>The scan's state right now, as one consistent value. Never throws.</summary>
    ScanStatusSnapshot GetStatus();

    /// <summary>Asks for a full scan with the stored settings, as the application's own Scan now
    /// action would. Returns at once: <see cref="ScanRequestOutcome.Started"/> when this call
    /// began one, <see cref="ScanRequestOutcome.Queued"/> when one was running and a follow-up was
    /// recorded, <see cref="ScanRequestOutcome.Refused"/> with a reason when no scan can run
    /// (no library folder configured, a database reset in progress).</summary>
    ScanRequestResult RequestScan();
}

/// <summary>One moment of the scan's state.</summary>
/// <param name="State">The web's vocabulary: <c>idle</c>, <c>scanning</c>, <c>ingesting</c> or
/// <c>complete</c>.</param>
/// <param name="Running">Whether a scan is in flight. Carried beside <paramref name="State"/>
/// rather than derived from it, so a state this port does not know cannot read as idle.</param>
/// <param name="PendingRescan">Whether another scan is recorded to follow the running one.</param>
/// <param name="StartedAt">When the current or last scan started.</param>
/// <param name="CompletedAt">When the last scan finished; null while one runs.</param>
/// <param name="Discovered">Files the walk found.</param>
/// <param name="Total">Files this scan has to ingest.</param>
/// <param name="Completed">Files ingested so far.</param>
/// <param name="Failed">Files that could not be ingested.</param>
/// <param name="Percent">0 to 100.</param>
/// <param name="Message">The status line, or empty.</param>
public sealed record ScanStatusSnapshot(
    string State, bool Running, bool PendingRescan = false,
    DateTimeOffset? StartedAt = null, DateTimeOffset? CompletedAt = null,
    int Discovered = 0, int Total = 0, int Completed = 0, int Failed = 0,
    double Percent = 0, string Message = "")
{
    /// <summary>No scan has run in this process.</summary>
    public static ScanStatusSnapshot Idle { get; } = new("idle", Running: false);
}

public enum ScanRequestOutcome { Started, Queued, Refused }

/// <param name="Reason">Why the request was refused, in words a user can act on; null
/// otherwise.</param>
public sealed record ScanRequestResult(ScanRequestOutcome Outcome, string? Reason = null)
{
    public static ScanRequestResult Started { get; } = new(ScanRequestOutcome.Started);
    public static ScanRequestResult Queued { get; } = new(ScanRequestOutcome.Queued);
    public static ScanRequestResult Refused(string reason) => new(ScanRequestOutcome.Refused, reason);
}

/// <summary>The port's default: no scan ever runs and none can be started. What the server uses
/// until the App supplies its own.</summary>
public sealed class NullScanControl : IScanControl
{
    public static NullScanControl Instance { get; } = new();

    public ScanStatusSnapshot GetStatus() => ScanStatusSnapshot.Idle;

    public ScanRequestResult RequestScan() => ScanRequestResult.Refused("Scanning is not available.");
}
