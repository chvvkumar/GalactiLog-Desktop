using System.Net;
using System.Net.Sockets;
using GalactiLog.Api.Endpoints;
using GalactiLog.Api.Mcp;
using GalactiLog.Api.Pipeline;
using GalactiLog.Core.Settings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GalactiLog.Api;

/// <summary>
/// The local HTTP server: owns one Kestrel instance and its whole life. The App holds one of
/// these for as long as it runs and tells it what the settings say.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing here throws into the caller.</b> A port another program holds, an address this
/// machine does not have, a setting that is not an address: each ends as a
/// <see cref="ApiServerStatus"/> and a log line, and the application carries on without the
/// server. <see cref="StartAsync"/>, <see cref="ApplyAsync"/> and <see cref="StopAsync"/> return
/// the status they left the server in.
/// </para>
/// <para>
/// <b>Binding.</b> Plain HTTP on 127.0.0.1, always, plus at most one more address the user
/// chose. Never a wildcard: an unspecified address (0.0.0.0, ::) is refused as a setting, not
/// widened into "every interface". When the extra address cannot be bound, typically a VPN
/// interface that is not up yet, the server still listens on this computer and says so in
/// <see cref="ApiServerStatus.Message"/>.
/// </para>
/// <para>
/// <b>Threading.</b> The three operations may be called from any thread and are serialized; a
/// second call waits for the first. <see cref="StatusChanged"/> is raised on the calling thread
/// after the operation has finished, so a subscriber that touches UI marshals for itself.
/// </para>
/// </remarks>
public sealed class ApiServer : IAsyncDisposable
{
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);

    private readonly ApiHostServices _host;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<ApiServer> _logger;
    private readonly Action<IServiceCollection>? _configureServices;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);

    // Held here, not in the per-start container, so a restart does not hand every client a
    // fresh request budget.
    private readonly WindowCounters _counters;

    private WebApplication? _app;
    private volatile ApiServerStatus _status = ApiServerStatus.Stopped;
    private ApiServerOptions? _options;

    /// <param name="host">The application's side: database, settings and ports.</param>
    /// <param name="loggerFactory">Where the server and everything in it logs. Not disposed.</param>
    /// <param name="configureServices">Runs last over the server's container on every start, so a
    /// registration made here replaces the default. Tests use it to swap a service for a fake.</param>
    /// <param name="timeProvider">The clock the rate limit windows run on.</param>
    public ApiServer(
        ApiHostServices host,
        ILoggerFactory loggerFactory,
        Action<IServiceCollection>? configureServices = null,
        TimeProvider? timeProvider = null)
    {
        _host = host;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<ApiServer>();
        _configureServices = configureServices;
        _time = timeProvider ?? TimeProvider.System;
        _counters = new WindowCounters(_time, ApiLimits.RateWindow);
    }

    /// <summary>What the server is doing now. Safe to read from any thread.</summary>
    public ApiServerStatus Status => _status;

    /// <summary>Raised after an operation has changed <see cref="Status"/>.</summary>
    public event EventHandler<ApiServerStatus>? StatusChanged;

    /// <summary>Stops whatever is running and starts the server these options describe; options
    /// with <see cref="ApiServerOptions.Enabled"/> off leave it stopped. Never throws.</summary>
    public Task<ApiServerStatus> StartAsync(ApiServerOptions options, CancellationToken ct = default)
        => RunAsync(() => RestartCoreAsync(options), ct);

    /// <summary>Makes the server match the options, restarting it only when they differ from the
    /// ones it is running on. Called with unchanged options after a failure, it tries again.
    /// Never throws. This is what a settings change calls.</summary>
    public Task<ApiServerStatus> ApplyAsync(ApiServerOptions options, CancellationToken ct = default)
        => RunAsync(
            () => options == _options && _status.State != ApiServerState.Failed
                ? Task.CompletedTask
                : RestartCoreAsync(options),
            ct);

    /// <summary>Stops the server. Safe when it is not running. Never throws.</summary>
    public Task<ApiServerStatus> StopAsync(CancellationToken ct = default)
        => RunAsync(
            async () =>
            {
                await StopCoreAsync();
                _options = null;
                _status = ApiServerStatus.Stopped;
            },
            ct);

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
    }

    private async Task<ApiServerStatus> RunAsync(Func<Task> operation, CancellationToken ct)
    {
        var before = _status;
        try
        {
            await _gate.WaitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return _status;
        }

        ApiServerStatus after;
        try
        {
            before = _status;
            await operation();
        }
        catch (Exception error)
        {
            // Every expected failure is already a status. This is the one that was not foreseen.
            _logger.LogError(error, "The local API server failed unexpectedly");
            _status = ApiServerStatus.Failed(error.Message);
        }
        finally
        {
            after = _status;
            _gate.Release();
        }

        if (!ReferenceEquals(before, after))
        {
            try
            {
                StatusChanged?.Invoke(this, after);
            }
            catch (Exception error)
            {
                _logger.LogError(error, "A subscriber to the local API server's status failed");
            }
        }

        return after;
    }

    private async Task RestartCoreAsync(ApiServerOptions options)
    {
        await StopCoreAsync();
        _options = options;
        if (!options.Enabled)
        {
            _status = ApiServerStatus.Stopped;
            return;
        }

        if (options.Port is < 0 or > IPEndPoint.MaxPort)
        {
            Fail($"{options.Port} is not a port number.");
            return;
        }

        var extra = ParseExtraAddress(options.ExtraBindAddress, out var warning);
        var (app, error) = await TryStartAsync(options, extra);
        if (app is null && extra is not null)
        {
            // The extra address is the likelier culprit, and losing it must not cost the user the
            // server on their own machine.
            warning = $"Could not listen on {extra}: {Describe(error!, options.Port, extra)} Listening on this computer only.";
            extra = null;
            (app, error) = await TryStartAsync(options, extra);
        }

        if (app is null)
        {
            Fail(Describe(error!, options.Port, extra));
            return;
        }

        _app = app;
        var endpoints = BoundEndpoints(app);
        _status = new ApiServerStatus(ApiServerState.Listening, endpoints, warning);
        if (warning is null)
        {
            _logger.LogInformation("The local API is listening on {Endpoints}", string.Join(", ", endpoints));
        }
        else
        {
            _logger.LogWarning("The local API is listening on {Endpoints}. {Warning}", string.Join(", ", endpoints), warning);
        }
    }

    private void Fail(string reason)
    {
        _status = ApiServerStatus.Failed(reason);
        _logger.LogWarning("The local API server did not start: {Reason}", reason);
    }

    private async Task StopCoreAsync()
    {
        var app = _app;
        _app = null;
        if (app is null)
        {
            return;
        }

        try
        {
            using var timeout = new CancellationTokenSource(StopTimeout);
            await app.StopAsync(timeout.Token);
        }
        catch (Exception error)
        {
            _logger.LogWarning(error, "The local API server did not stop cleanly");
        }

        await DisposeQuietlyAsync(app);
        _logger.LogInformation("The local API server stopped");
    }

    private async Task<(WebApplication? App, Exception? Error)> TryStartAsync(ApiServerOptions options, IPAddress? extra)
    {
        WebApplication? app = null;
        try
        {
            app = Build(options, extra);
            await app.StartAsync();
            return (app, null);
        }
        catch (Exception error)
        {
            if (app is not null)
            {
                await DisposeQuietlyAsync(app);
            }

            return (null, error);
        }
    }

    private WebApplication Build(ApiServerOptions options, IPAddress? extra)
    {
        // The empty builder reads no appsettings file, no environment variable and no command
        // line, and adds no logging provider: the server is configured by this method alone, so
        // an ASPNETCORE_URLS in the user's environment cannot move it off loopback.
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = ApiLimits.MaxRequestBodyBytes;
            kestrel.Listen(IPAddress.Loopback, options.Port);
            if (extra is not null)
            {
                kestrel.Listen(extra, options.Port);
            }
        });

        builder.Services.AddApiServices(_host, options, new HostRules(extra), _counters, _loggerFactory, _time);
        _configureServices?.Invoke(builder.Services);

        var app = builder.Build();

        // The order is the security model. Outermost, every failure becomes the error envelope.
        // Then the request must be addressed to this server and not sent by a foreign page. Then
        // routing, so the key check can see whether the matched route writes. Then the key check,
        // in front of every endpoint there is.
        app.UseMiddleware<ErrorEnvelopeMiddleware>();
        app.UseMiddleware<HostOriginMiddleware>();
        app.UseRouting();
        app.UseMiddleware<ApiKeyAuthMiddleware>();

        app.MapV1();
        if (options.McpEnabled)
        {
            app.MapApiMcp();
        }

        return app;
    }

    // Null means loopback only. A value that cannot be used is reported, never bound as
    // something wider than what was asked for.
    private static IPAddress? ParseExtraAddress(string? configured, out string? warning)
    {
        warning = null;
        if (string.IsNullOrWhiteSpace(configured))
        {
            return null;
        }

        if (!IpLiteral.TryParse(configured, out var address))
        {
            warning = $"'{configured}' is not an IP address. Listening on this computer only.";
            return null;
        }

        if (IpLiteral.IsUnspecified(address))
        {
            warning = $"'{configured}' means every network interface, which the local API does not listen on. Listening on this computer only.";
            return null;
        }

        // 127.0.0.1 is always bound; binding it twice would fail the start.
        return address.Equals(IPAddress.Loopback) ? null : address;
    }

    private static IReadOnlyList<string> BoundEndpoints(WebApplication app)
    {
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses;
        return addresses is null ? [] : [.. addresses];
    }

    private static string Describe(Exception error, int port, IPAddress? extra)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            if (current is SocketException socket)
            {
                return socket.SocketErrorCode switch
                {
                    SocketError.AddressAlreadyInUse => $"Port {port} is already in use by another program.",
                    SocketError.AddressNotAvailable when extra is not null => $"The address {extra} is not available on this computer.",
                    SocketError.AccessDenied => $"The system refused access to port {port}.",
                    _ => socket.Message,
                };
            }
        }

        return error.Message;
    }

    private async Task DisposeQuietlyAsync(WebApplication app)
    {
        try
        {
            await app.DisposeAsync();
        }
        catch (Exception error)
        {
            _logger.LogDebug(error, "Disposing the local API server's host failed");
        }
    }
}
