using GalactiLog.Api.Ports;
using GalactiLog.Core.Scanning;
using GalactiLog.Data.Entities;
using GalactiLog.Data.Ingest;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GalactiLog.App.Services;

/// <summary>
/// The scan as the local API sees it: a status snapshot it can read from any request thread, and
/// a way to ask for a scan that returns at once.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not <see cref="ScanStatusService"/>.</b> That service is a UI-thread mirror: its
/// properties are written inside dispatcher posts and lag the coordinator by one. A request
/// thread must not read them and must not wait on the dispatcher, so this type keeps its own
/// record of the scan, fed by the same two coordinator events on whichever thread raises them.
/// The status bar, the job list and the activity log still come from the coordinator through
/// <see cref="ScanStatusService"/>, which is why a scan asked for here looks exactly like one the
/// user started.
/// </para>
/// <para>
/// <b>Threading.</b> The record is one immutable object behind a volatile reference. Writers (the
/// scan's own threads) replace it under <see cref="_writeGate"/>; a reader takes the reference
/// and never a lock, so <see cref="GetStatus"/> cannot wait behind a scan.
/// </para>
/// <para>
/// Every collaborator is a delegate, so the type constructs in a test with no coordinator and no
/// database. <c>AppHost</c> binds them to the one <c>ScanCoordinator</c> and attaches
/// <see cref="OnProgress"/> and <see cref="OnScanFinished"/> to its events.
/// </para>
/// </remarks>
public sealed class ApiScanControl : IScanControl
{
    public const string NoLibraryFolderReason = "No library folder is set up in GalactiLog yet.";

    public const string ResolvingReason =
        "GalactiLog is resolving target names. Try again when that has finished.";

    public const string CouldNotStartReason = "The scan could not be started.";

    public const string ClosingReason = "GalactiLog is closing.";

    private const string Idle = "idle";
    private const string Scanning = "scanning";
    private const string Ingesting = "ingesting";
    private const string Complete = "complete";

    private readonly Func<bool> _isRunning;
    private readonly Func<bool> _hasPendingFollowUp;
    private readonly Func<bool> _isResolving;
    private readonly Func<ScanRun?> _latestRun;
    private readonly Func<string?> _refusal;
    private readonly Func<bool> _hasLibraryFolder;
    private readonly Func<CancellationToken, Task> _run;
    private readonly Action<Func<Task>> _dispatch;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    private readonly Lock _writeGate = new();

    // Serializes RequestScan, so two requests arriving together cannot both read "not running"
    // and both answer Started.
    private readonly Lock _requestGate = new();

    // Set by Close, at shutdown, and never cleared.
    private volatile bool _closed;

    // Null until the first scan event or the first status read, whichever comes first.
    private volatile Record? _record;

    /// <param name="isRunning">Normally <c>ScanCoordinator.IsRunning</c>.</param>
    /// <param name="hasPendingFollowUp">Normally <c>ScanCoordinator.HasPendingFollowUp</c>.</param>
    /// <param name="isResolving">Normally <c>ScanCoordinator.ResolutionInProgress</c>: a scan
    /// refuses while the unresolved-name retry holds its lease, and records no follow-up.</param>
    /// <param name="latestRun">Normally <c>ScanRunRepository.Latest</c>. Read once, on the first
    /// status request made before any scan has run in this process, never at construction.</param>
    /// <param name="refusal">Normally <c>ManualScanGate.RemoteRefusal</c>: the reason a scan may
    /// not start while settings edits are staged, or null.</param>
    /// <param name="hasLibraryFolder">Whether <c>general.scan_roots</c> names any folder.</param>
    /// <param name="run">Normally <c>ScanCoordinator.RunAsync(ScanTrigger.Api, null, token)</c>.
    /// </param>
    /// <param name="dispatch">How to run the scan off the request thread. Defaults to
    /// <c>Task.Run</c>; a test passes its own to hold or observe the start.</param>
    public ApiScanControl(
        Func<bool> isRunning,
        Func<bool> hasPendingFollowUp,
        Func<bool> isResolving,
        Func<ScanRun?> latestRun,
        Func<string?> refusal,
        Func<bool> hasLibraryFolder,
        Func<CancellationToken, Task> run,
        ILogger? logger = null,
        TimeProvider? timeProvider = null,
        Action<Func<Task>>? dispatch = null)
    {
        _isRunning = isRunning;
        _hasPendingFollowUp = hasPendingFollowUp;
        _isResolving = isResolving;
        _latestRun = latestRun;
        _refusal = refusal;
        _hasLibraryFolder = hasLibraryFolder;
        _run = run;
        _logger = logger ?? NullLogger.Instance;
        _time = timeProvider ?? TimeProvider.System;
        _dispatch = dispatch ?? (work => _ = Task.Run(work));
    }

    /// <inheritdoc />
    public ScanStatusSnapshot GetStatus()
    {
        try
        {
            var record = _record ?? Seed();
            var running = _isRunning();
            var pending = running && _hasPendingFollowUp();

            // The coordinator's flag and this record are written by different statements, so for
            // an instant they can disagree: a scan that has started and not yet reported, or one
            // that has stopped and not yet raised its finish. The flag is the truth about
            // whether a scan is in flight, so the state is made to agree with it.
            var state = running
                ? record.State is Scanning or Ingesting ? record.State : Scanning
                : record.State is Scanning or Ingesting ? Complete : record.State;

            return new ScanStatusSnapshot(
                state,
                running,
                pending,
                record.StartedAt,
                running ? null : record.CompletedAt,
                record.Discovered,
                record.Total,
                record.Completed,
                record.Failed,
                record.Percent,
                record.Message);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Reading the scan status for the local API failed");
            return ScanStatusSnapshot.Idle;
        }
    }

    /// <inheritdoc />
    public ScanRequestResult RequestScan()
    {
        try
        {
            lock (_requestGate)
            {
                if (_closed)
                {
                    return ScanRequestResult.Refused(ClosingReason);
                }

                if (_refusal() is { } reason)
                {
                    return ScanRequestResult.Refused(reason);
                }

                if (!_hasLibraryFolder())
                {
                    return ScanRequestResult.Refused(NoLibraryFolderReason);
                }

                // The coordinator answers a scan arriving during a name retry "already running"
                // and records nothing to follow it, so Queued would be a promise nobody keeps.
                if (_isResolving())
                {
                    return ScanRequestResult.Refused(ResolvingReason);
                }

                // Read before the scan is handed to the pool, which is what makes the answer this
                // request's own: the coordinator's first statements run synchronously on the
                // thread that calls it, database reads included, so the call itself cannot be
                // made here. Another trigger (the watcher, the scheduler, the user) winning the
                // gap between this read and the pool thread's call turns a Started into a queued
                // follow-up; the scan still runs, exactly once.
                var running = _isRunning();
                _dispatch(RunGuardedAsync);
                return running ? ScanRequestResult.Queued : ScanRequestResult.Started;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Starting a scan for the local API failed");
            return ScanRequestResult.Refused(CouldNotStartReason);
        }
    }

    /// <summary>Attached to <c>ScanCoordinator.ProgressChanged</c>. Raised on the scan's own
    /// threads, at most ten times a second.</summary>
    public void OnProgress(object? sender, ScanProgress progress)
    {
        lock (_writeGate)
        {
            var current = _record;

            // The first envelope after a finish, or the first ever, opens a new run.
            var next = current is { InFlight: true }
                ? current
                : new Record(Scanning, InFlight: true, StartedAt: _time.GetUtcNow());

            _record = progress.Task switch
            {
                ScanTaskNames.Discovery => next with { State = Scanning, Percent = 0, Message = progress.Message },

                // The walk is over, so its total is the number of files it found.
                ScanTaskNames.Classify => next with
                {
                    State = Scanning,
                    Discovered = Math.Max(progress.TotalSteps, 0),
                    Percent = Bounded(progress.Percent),
                    Message = progress.Message,
                },
                ScanTaskNames.Ingest => next with
                {
                    State = Ingesting,
                    Total = Math.Max(progress.TotalSteps, 0),
                    Completed = Math.Max(progress.Step, 0),
                    Percent = Bounded(progress.Percent),
                    Message = progress.Message,
                },

                // Everything after the ingest: pruning, guide logs, duplicates, thumbnails. The
                // files are in, and the counts above are left as the ingest reported them.
                _ => next with
                {
                    State = Ingesting,
                    Percent = Bounded(progress.Percent),
                    Message = progress.Message,
                },
            };
        }
    }

    /// <summary>Attached to <c>ScanCoordinator.ScanFinished</c>. Raised once per run, on the
    /// thread that ran it.</summary>
    public void OnScanFinished(object? sender, ScanFinishedEventArgs e)
    {
        lock (_writeGate)
        {
            var current = _record ?? new Record(Complete, InFlight: false, StartedAt: null);
            var finished = current with
            {
                State = Complete,
                InFlight = false,
                CompletedAt = _time.GetUtcNow(),
                Percent = e.State == "complete" ? 100 : current.Percent,
                Message = FinishedMessage(e.State),
            };

            _record = e.Outcome is { } outcome
                ? finished with
                {
                    Discovered = outcome.Discovered,
                    Total = outcome.NewFiles + outcome.ChangedFiles,
                    Completed = outcome.Completed,
                    Failed = outcome.Failed,
                }
                : finished;
        }
    }

    /// <summary>
    /// Refuses every later <see cref="RequestScan"/>. Called first thing at shutdown, beside the
    /// watcher's and the scheduler's stop, so a request still being served cannot start a scan
    /// underneath the drain that is waiting for the last one to end.
    /// </summary>
    public void Close()
    {
        lock (_requestGate)
        {
            _closed = true;
        }
    }

    private async Task RunGuardedAsync()
    {
        // A request accepted just before Close, whose scan had not left the pool's queue yet.
        if (_closed)
        {
            return;
        }

        try
        {
            await _run(CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Cancelled from the status bar or by shutdown, like any other scan.
        }
        catch (Exception ex)
        {
            // The coordinator has already recorded the failed run and raised its finish.
            _logger.LogWarning(ex, "A scan started through the local API failed");
        }
    }

    // The last run the database knows about, for a status asked for before any scan has run in
    // this process. Under the write gate so a scan event arriving meanwhile is not overwritten.
    private Record Seed()
    {
        var latest = _latestRun();
        lock (_writeGate)
        {
            return _record ??= latest is null
                ? new Record(Idle, InFlight: false, StartedAt: null)
                : new Record(
                    Complete,
                    InFlight: false,
                    StartedAt: Utc(latest.StartedAt),
                    CompletedAt: latest.FinishedAt is { } finishedAt ? Utc(finishedAt) : null,
                    Discovered: latest.Discovered,
                    Total: latest.NewFiles + latest.ChangedFiles,
                    Completed: latest.Completed,
                    Failed: latest.Failed,
                    Percent: latest.State == "complete" ? 100 : 0,
                    Message: FinishedMessage(latest.State));
        }
    }

    private static string FinishedMessage(string state) => state switch
    {
        "complete" => "Scan complete",
        "cancelled" => "Scan cancelled",

        // A row another process (a command-line scan) is still writing.
        "running" => "",
        _ => "Scan failed",
    };

    private static DateTimeOffset Utc(DateTime value)
        => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static double Bounded(double percent)
        => double.IsFinite(percent) ? Math.Clamp(percent, 0, 100) : 0;

    private sealed record Record(
        string State,
        bool InFlight,
        DateTimeOffset? StartedAt,
        DateTimeOffset? CompletedAt = null,
        int Discovered = 0,
        int Total = 0,
        int Completed = 0,
        int Failed = 0,
        double Percent = 0,
        string Message = "");
}
