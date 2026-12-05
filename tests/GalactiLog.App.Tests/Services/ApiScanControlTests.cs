using System.ComponentModel;
using GalactiLog.Api.Ports;
using GalactiLog.App.Services;
using GalactiLog.App.Tests.TestSupport;
using GalactiLog.App.ViewModels;
using GalactiLog.Core.Scanning;
using GalactiLog.Data.Entities;
using GalactiLog.Data.Ingest;
using GalactiLog.Data.Repositories;
using Xunit;

namespace GalactiLog.App.Tests.Services;

// The local API's scan port. Delegates throughout, so every case but the last runs with no
// coordinator and no database; the last wires a real coordinator the way AppHost does.
public class ApiScanControlTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    private sealed class Dirty : IPendingEdits
    {
        private bool _pending;
        public event PropertyChangedEventHandler? PropertyChanged;
        public string Label => "Library";
        public string NavigationKey => "library";
        public string? SaveRefusal => null;
        public bool HasPendingEdits
        {
            get => _pending;
            set { _pending = value; PropertyChanged?.Invoke(this, new(nameof(HasPendingEdits))); }
        }
        public Task SaveAsync() => Task.CompletedTask;
        public void Discard() => HasPendingEdits = false;
    }

    private sealed class Rig
    {
        public bool Running;
        public bool Pending;
        public bool Resolving;
        public bool HasFolder = true;
        public string? Refusal { get; set; }
        public ScanRun? Latest;
        public int LatestReads;
        public int Runs;
        public readonly List<Func<Task>> Dispatched = [];

        public ApiScanControl Build(bool runInline = true) => new(
            () => Running,
            () => Pending,
            () => Resolving,
            () =>
            {
                Interlocked.Increment(ref LatestReads);
                return Latest;
            },
            () => Refusal,
            () => HasFolder,
            _ =>
            {
                Interlocked.Increment(ref Runs);
                return Task.CompletedTask;
            },
            dispatch: work =>
            {
                Dispatched.Add(work);
                if (runInline)
                {
                    work().GetAwaiter().GetResult();
                }
            });
    }

    // ---- RequestScan --------------------------------------------------------------------------

    [Fact]
    public void RequestScan_WhenIdle_StartsOne()
    {
        var rig = new Rig();

        var result = rig.Build().RequestScan();

        Assert.Equal(ScanRequestOutcome.Started, result.Outcome);
        Assert.Null(result.Reason);
        Assert.Equal(1, rig.Runs);
    }

    [Fact]
    public void RequestScan_WhileOneIsRunning_IsQueued_AndStillReachesTheCoordinator()
    {
        // The coordinator records the follow-up itself when it is asked during a run, so the
        // request has to reach it for "queued" to be true.
        var rig = new Rig { Running = true };

        var result = rig.Build().RequestScan();

        Assert.Equal(ScanRequestOutcome.Queued, result.Outcome);
        Assert.Equal(1, rig.Runs);
    }

    [Fact]
    public void RequestScan_ReturnsBeforeTheScanRuns()
    {
        var rig = new Rig();

        var result = rig.Build(runInline: false).RequestScan();

        Assert.Equal(ScanRequestOutcome.Started, result.Outcome);
        Assert.Single(rig.Dispatched);
        Assert.Equal(0, rig.Runs);
    }

    [Fact]
    public void RequestScan_WhileSettingsEditsAreStaged_IsRefusedWithTheGatesReason_AndRunsNothing()
    {
        // The real gate over the real registry: the same rule the three scan buttons obey.
        var registry = new PendingEditsRegistry();
        var source = new Dirty { HasPendingEdits = true };
        registry.Register(source);
        var gate = new ManualScanGate(registry, (_, _) => Task.CompletedTask, action => action());
        var runs = 0;
        var control = new ApiScanControl(
            () => false, () => false, () => false, () => null,
            () => gate.RemoteRefusal,
            () => true,
            _ =>
            {
                runs++;
                return Task.CompletedTask;
            },
            dispatch: work => work().GetAwaiter().GetResult());

        var refused = control.RequestScan();

        Assert.Equal(ScanRequestOutcome.Refused, refused.Outcome);
        Assert.Equal(ManualScanGate.RemoteRefusalReason, refused.Reason);
        Assert.Equal(0, runs);

        // Nobody pressed a button, so nothing is posted beside the save bar.
        Assert.Null(registry.Notice);

        source.Discard();
        Assert.Equal(ScanRequestOutcome.Started, control.RequestScan().Outcome);
        Assert.Equal(1, runs);
    }

    [Fact]
    public void RequestScan_WithNoLibraryFolder_IsRefused()
    {
        var rig = new Rig { HasFolder = false };

        var result = rig.Build().RequestScan();

        Assert.Equal(ScanRequestOutcome.Refused, result.Outcome);
        Assert.Equal(ApiScanControl.NoLibraryFolderReason, result.Reason);
        Assert.Equal(0, rig.Runs);
    }

    [Fact]
    public void RequestScan_WhileNamesAreBeingResolved_IsRefused_NotQueued()
    {
        // The coordinator answers "already running" during a retry and records no follow-up.
        var rig = new Rig { Resolving = true };

        var result = rig.Build().RequestScan();

        Assert.Equal(ScanRequestOutcome.Refused, result.Outcome);
        Assert.Equal(ApiScanControl.ResolvingReason, result.Reason);
        Assert.Equal(0, rig.Runs);
    }

    [Fact]
    public async Task RequestScan_AfterClose_IsRefused_AndAScanAlreadyHandedOverDoesNotStart()
    {
        var rig = new Rig();
        var control = rig.Build(runInline: false);
        Assert.Equal(ScanRequestOutcome.Started, control.RequestScan().Outcome);

        control.Close();
        await rig.Dispatched.Single()();

        Assert.Equal(0, rig.Runs);
        var result = control.RequestScan();
        Assert.Equal(ScanRequestOutcome.Refused, result.Outcome);
        Assert.Equal(ApiScanControl.ClosingReason, result.Reason);
    }

    [Fact]
    public void RequestScan_WhenACollaboratorThrows_IsRefused_NeverThrown()
    {
        var control = new ApiScanControl(
            () => throw new InvalidOperationException("boom"),
            () => false, () => false, () => null, () => null, () => true,
            _ => Task.CompletedTask);

        var result = control.RequestScan();

        Assert.Equal(ScanRequestOutcome.Refused, result.Outcome);
        Assert.Equal(ApiScanControl.CouldNotStartReason, result.Reason);
    }

    // ---- GetStatus ----------------------------------------------------------------------------

    [Fact]
    public void GetStatus_BeforeAnyScan_WithNoStoredRun_IsIdle()
    {
        var status = new Rig().Build().GetStatus();

        Assert.Equal("idle", status.State);
        Assert.False(status.Running);
        Assert.Null(status.StartedAt);
    }

    [Fact]
    public void GetStatus_BeforeAnyScan_ReportsTheLastStoredRun_AndReadsItOnce()
    {
        var rig = new Rig
        {
            Latest = new ScanRun
            {
                StartedAt = new DateTime(2026, 3, 1, 20, 0, 0),
                FinishedAt = new DateTime(2026, 3, 1, 20, 5, 0),
                State = "complete",
                Discovered = 120,
                NewFiles = 7,
                ChangedFiles = 3,
                Completed = 9,
                Failed = 1,
            },
        };
        var control = rig.Build();

        var status = control.GetStatus();
        control.GetStatus();

        Assert.Equal("complete", status.State);
        Assert.False(status.Running);
        Assert.Equal(new DateTimeOffset(2026, 3, 1, 20, 0, 0, TimeSpan.Zero), status.StartedAt);
        Assert.Equal(new DateTimeOffset(2026, 3, 1, 20, 5, 0, TimeSpan.Zero), status.CompletedAt);
        Assert.Equal((120, 10, 9, 1), (status.Discovered, status.Total, status.Completed, status.Failed));
        Assert.Equal(100, status.Percent);
        Assert.Equal(1, rig.LatestReads);
    }

    [Fact]
    public void GetStatus_FollowsARunFromDiscoveryToFinish()
    {
        var rig = new Rig { Running = true };
        var control = rig.Build();

        control.OnProgress(null, new ScanProgress(ScanTaskNames.Discovery, 0, 0, "Discovering files..."));
        var discovering = control.GetStatus();
        Assert.Equal("scanning", discovering.State);
        Assert.True(discovering.Running);
        Assert.NotNull(discovering.StartedAt);
        Assert.Null(discovering.CompletedAt);

        control.OnProgress(null, new ScanProgress(ScanTaskNames.Classify, 40, 40, "Classification complete"));
        Assert.Equal(40, control.GetStatus().Discovered);

        control.OnProgress(null, new ScanProgress(ScanTaskNames.Ingest, 5, 20, "Ingested 5/20 files"));
        var ingesting = control.GetStatus();
        Assert.Equal("ingesting", ingesting.State);
        Assert.Equal((40, 20, 5), (ingesting.Discovered, ingesting.Total, ingesting.Completed));
        Assert.Equal(25, ingesting.Percent);
        Assert.Equal("Ingested 5/20 files", ingesting.Message);

        // A later phase keeps the ingest's counts.
        control.OnProgress(null, new ScanProgress(ScanTaskNames.Dedup, 1, 2, "Finding duplicates"));
        var later = control.GetStatus();
        Assert.Equal("ingesting", later.State);
        Assert.Equal((20, 5), (later.Total, later.Completed));

        rig.Running = false;
        control.OnScanFinished(null, new ScanFinishedEventArgs(
            new ScanRunOutcome(1, "complete", 40, 18, 2, 19, 1, 0, 0), null));
        var done = control.GetStatus();
        Assert.Equal("complete", done.State);
        Assert.False(done.Running);
        Assert.NotNull(done.CompletedAt);
        Assert.Equal((40, 20, 19, 1), (done.Discovered, done.Total, done.Completed, done.Failed));
        Assert.Equal(100, done.Percent);
        Assert.Equal(0, rig.LatestReads);
    }

    [Fact]
    public void GetStatus_ReportsThePendingFollowUp_OnlyWhileAScanRuns()
    {
        var rig = new Rig { Running = true, Pending = true };
        var control = rig.Build();

        Assert.True(control.GetStatus().PendingRescan);

        rig.Running = false;
        Assert.False(control.GetStatus().PendingRescan);
    }

    [Fact]
    public void GetStatus_AgreesWithTheCoordinatorsFlag_WhenTheRecordLagsIt()
    {
        var rig = new Rig { Running = true };
        var control = rig.Build();

        // Started, nothing reported yet.
        var started = control.GetStatus();
        Assert.Equal(("scanning", true), (started.State, started.Running));

        // Stopped, finish not raised yet.
        control.OnProgress(null, new ScanProgress(ScanTaskNames.Ingest, 1, 2, "Ingested 1/2 files"));
        rig.Running = false;
        var stopped = control.GetStatus();
        Assert.Equal(("complete", false), (stopped.State, stopped.Running));
    }

    [Fact]
    public void GetStatus_WhenACollaboratorThrows_IsIdle_NeverThrown()
    {
        var control = new ApiScanControl(
            () => false, () => false, () => false,
            () => throw new InvalidOperationException("database is locked"),
            () => null, () => true, _ => Task.CompletedTask);

        Assert.Equal(ScanStatusSnapshot.Idle, control.GetStatus());
    }

    [Fact]
    public async Task GetStatus_UnderConcurrentWritersAndReaders_AlwaysReturnsOneWholeRecord()
    {
        // Every envelope a writer sends has Step == TotalSteps, so a reader that ever saw a
        // half-written record would see the two differ.
        var rig = new Rig { Running = true };
        var control = rig.Build();
        using var stop = new CancellationTokenSource();
        var torn = 0;
        var failures = 0;

        var writers = Enumerable.Range(0, 4).Select(writer => Task.Run(() =>
        {
            for (var i = 1; !stop.IsCancellationRequested; i++)
            {
                var n = (writer * 1000) + (i % 1000) + 1;
                control.OnProgress(null, new ScanProgress(ScanTaskNames.Ingest, n, n, $"Ingested {n}/{n} files"));
                if (i % 200 == 0)
                {
                    control.OnScanFinished(null, new ScanFinishedEventArgs(
                        new ScanRunOutcome(1, "complete", n, n, 0, n, 0, 0, 0), null));
                }
            }
        })).ToArray();

        var readers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 20_000; i++)
            {
                try
                {
                    var status = control.GetStatus();
                    if (status.Total != status.Completed)
                    {
                        Interlocked.Increment(ref torn);
                    }

                    control.RequestScan();
                }
                catch (Exception)
                {
                    Interlocked.Increment(ref failures);
                }
            }
        })).ToArray();

        await Task.WhenAll(readers).WaitAsync(Budget);
        await stop.CancelAsync();
        await Task.WhenAll(writers).WaitAsync(Budget);

        Assert.Equal(0, failures);
        Assert.Equal(0, torn);
    }

    // ---- the real coordinator -----------------------------------------------------------------

    [Fact]
    public async Task ARequestedScan_RunsThroughTheCoordinator_AsAnApiRun_AndTheUiMirrorSeesIt()
    {
        using var settings = new SettingsFixture();
        settings.Save(general => general with { ScanRoots = [settings.Root] });
        var coordinator = ScanCoordinatorTestFactory.Create(settings);
        var runs = new ScanRunRepository(settings.ConnectionString);

        // The status bar's source: it follows the coordinator, whatever asked for the scan.
        var posted = new List<Action>();
        using var scanStatus = new ScanStatusService(coordinator, action => { lock (posted) { posted.Add(action); } });

        var control = new ApiScanControl(
            () => coordinator.IsRunning,
            () => coordinator.HasPendingFollowUp,
            () => coordinator.ResolutionInProgress,
            runs.Latest,
            () => null,
            () => true,
            token => coordinator.RunAsync(ScanTrigger.Api, null, token));
        coordinator.ProgressChanged += control.OnProgress;
        coordinator.ScanFinished += control.OnScanFinished;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.ScanFinished += (_, _) => finished.TrySetResult();

        var result = control.RequestScan();
        await finished.Task.WaitAsync(Budget);
        Assert.True(await coordinator.WaitForIdleAsync(Budget));

        Assert.Equal(ScanRequestOutcome.Started, result.Outcome);
        Assert.Equal("api", runs.Latest()!.Trigger);
        var status = control.GetStatus();
        Assert.Equal(("complete", false), (status.State, status.Running));
        Assert.NotNull(status.CompletedAt);
        lock (posted)
        {
            Assert.NotEmpty(posted);
        }
    }
}
