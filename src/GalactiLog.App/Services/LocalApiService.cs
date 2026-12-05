using GalactiLog.Api;
using GalactiLog.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GalactiLog.App.Services;

/// <summary>
/// The local API server's life inside the application: started beside the watcher and the
/// scheduler, re-applied whenever a save changes one of its settings, and stopped at shutdown.
/// </summary>
/// <remarks>
/// <para>
/// <b>GUI only.</b> <c>App.OnFrameworkInitializationCompleted</c> is the one caller of
/// <see cref="Start"/>, and the CLI branch of <c>Program.Main</c> returns before Avalonia is
/// built, so a command-line run never constructs this service and never opens a port.
/// </para>
/// <para>
/// <b>Nothing here can fail the application.</b> <see cref="ApiServer"/> turns every failure
/// into an <see cref="ApiServerStatus"/>: a port another program holds leaves the server
/// reporting why and the rest of the application running. <see cref="Start"/> returns at once;
/// the bind happens on the thread pool.
/// </para>
/// <para>
/// <b>Ordering.</b> Every apply is chained behind the previous one, so two saves in quick
/// succession reach the server in the order they were made and the last one is what it ends up
/// running. A save that changes none of the server's settings costs one record comparison.
/// </para>
/// </remarks>
public sealed class LocalApiService : IDisposable
{
    /// <summary>How long shutdown waits for the server to let go of its port. It was asked to
    /// stop before the scan drain began, so this is normally already over.</summary>
    internal static readonly TimeSpan StopBudget = TimeSpan.FromSeconds(2);

    private readonly ApiServer _server;
    private readonly Func<GeneralSettings> _getGeneral;
    private readonly Action<EventHandler<GeneralSettings>> _subscribe;
    private readonly Action<EventHandler<GeneralSettings>> _unsubscribe;
    private readonly Action? _onStopping;
    private readonly ILogger _logger;

    private readonly Lock _gate = new();
    private Task _chain = Task.CompletedTask;
    private ApiServerOptions? _requested;
    private bool _started;
    private bool _stopping;
    private bool _disposed;

    /// <param name="server">The one server. Owned: stopped by <see cref="BeginStop"/>.</param>
    /// <param name="getGeneral">The general document as it stands. <c>AppHost</c> passes its memo,
    /// so starting reads no database.</param>
    /// <param name="subscribeGeneralChanged">Normally
    /// <c>handler =&gt; settingsStore.GeneralChanged += handler</c>.</param>
    /// <param name="unsubscribeGeneralChanged">Its pair.</param>
    /// <param name="onStopping">Runs first in <see cref="BeginStop"/>. <c>AppHost</c> passes the
    /// scan port's <c>Close</c>, so no request can start a scan once shutdown has begun.</param>
    public LocalApiService(
        ApiServer server,
        Func<GeneralSettings> getGeneral,
        Action<EventHandler<GeneralSettings>> subscribeGeneralChanged,
        Action<EventHandler<GeneralSettings>> unsubscribeGeneralChanged,
        Action? onStopping = null,
        ILogger? logger = null)
    {
        _server = server;
        _getGeneral = getGeneral;
        _subscribe = subscribeGeneralChanged;
        _unsubscribe = unsubscribeGeneralChanged;
        _onStopping = onStopping;
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>What the server is doing now. Safe to read from any thread.</summary>
    public ApiServerStatus Status => _server.Status;

    /// <summary>Raised after the server's status has changed, on a thread-pool thread. A
    /// subscriber that touches a binding posts for itself.</summary>
    public event EventHandler<ApiServerStatus>? StatusChanged
    {
        add => _server.StatusChanged += value;
        remove => _server.StatusChanged -= value;
    }

    /// <summary>Whether <see cref="Dispose"/> has run.</summary>
    internal bool IsDisposed => _disposed;

    /// <summary>The tail of the apply chain, so a test awaits it instead of sleeping.</summary>
    internal Task PendingApply
    {
        get { lock (_gate) { return _chain; } }
    }

    /// <summary>
    /// Follows the settings and brings the server to what they say. Returns at once. Idempotent.
    /// </summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_started || _stopping)
            {
                return;
            }

            _started = true;
        }

        // Subscribed before the first apply, so a save landing in between is not missed: it is
        // queued, and the apply below reads a document at least as new.
        _subscribe(OnGeneralChanged);
        Request(ReadOptions(), force: false);
    }

    /// <summary>
    /// Starts the server again on the settings as they stand, whatever state it is in. What the
    /// settings page's "Try again" does after a failed start, or after the chosen network address
    /// was not there to bind.
    /// </summary>
    public void Retry()
    {
        lock (_gate)
        {
            if (!_started || _stopping)
            {
                return;
            }
        }

        Request(ReadOptions(), force: true);
    }

    /// <summary>
    /// Begins shutting the server down and returns at once: unfollows the settings, closes the
    /// scan port, and queues the stop behind whatever apply is in flight. Idempotent.
    /// </summary>
    public void BeginStop()
    {
        Task chain;
        lock (_gate)
        {
            if (_stopping)
            {
                return;
            }

            _stopping = true;
            chain = _chain;
        }

        try
        {
            _onStopping?.Invoke();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Closing the local API's scan port failed");
        }

        _unsubscribe(OnGeneralChanged);
        lock (_gate)
        {
            _chain = chain.ContinueWith(_ => _server.StopAsync(), TaskScheduler.Default).Unwrap();
        }
    }

    /// <summary>Waits for the stop <see cref="BeginStop"/> queued. Returns whether the server
    /// had stopped inside <paramref name="budget"/>.</summary>
    public bool WaitForStop(TimeSpan budget)
    {
        try
        {
            return PendingApply.Wait(budget > TimeSpan.Zero ? budget : TimeSpan.Zero);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Waiting for the local API server to stop failed");
            return false;
        }
    }

    /// <summary>The container's own teardown, after the window is gone. The shutdown handler has
    /// normally stopped the server already, which makes this a no-op.</summary>
    public void Dispose()
    {
        _disposed = true;
        BeginStop();
        WaitForStop(StopBudget);
    }

    // Raised on whichever thread saved. The comparison is all it does there.
    private void OnGeneralChanged(object? sender, GeneralSettings general)
        => Request(ApiServerOptions.FromSettings(general), force: false);

    private ApiServerOptions ReadOptions()
    {
        try
        {
            return ApiServerOptions.FromSettings(_getGeneral());
        }
        catch (Exception ex)
        {
            // An unreadable document is not a reason to open a port: off is the safe reading.
            _logger.LogWarning(ex, "Reading the local API's settings failed; the server stays off");
            return new ApiServerOptions { Enabled = false };
        }
    }

    private void Request(ApiServerOptions options, bool force)
    {
        lock (_gate)
        {
            if (_stopping || (!force && options == _requested))
            {
                return;
            }

            _requested = options;

            // ApplyAsync and StartAsync never throw; each ends as a status and a log line.
            _chain = _chain
                .ContinueWith(
                    _ => force ? _server.StartAsync(options) : _server.ApplyAsync(options),
                    TaskScheduler.Default)
                .Unwrap();
        }
    }
}
