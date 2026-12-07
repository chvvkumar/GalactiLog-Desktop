using System.Net;
using System.Net.Sockets;
using GalactiLog.Api;
using GalactiLog.App.Services;
using GalactiLog.Core.Settings;
using GalactiLog.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace GalactiLog.App.Tests.Services;

// The local API server's life inside the application, over the real server on loopback. Each
// case takes a port the system has just handed out, so cases do not collide with each other or
// with a GalactiLog that is running on the default port.
public class LocalApiServiceTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    private sealed class Rig : IAsyncDisposable
    {
        private readonly SettingsFixture _settings = new();
        private readonly ApiServer _server;
        private EventHandler<GeneralSettings>? _followers;

        public Rig(GeneralSettings general)
        {
            General = general;
            _server = new ApiServer(
                new ApiHostServices
                {
                    Database = new DatabaseConnectionString(_settings.ConnectionString),
                    Settings = _settings.Store,
                },
                NullLoggerFactory.Instance);
            Service = new LocalApiService(
                _server,
                () => General,
                handler => _followers += handler,
                handler => _followers -= handler,
                onStopping: () => Stoppings++);
        }

        public GeneralSettings General { get; private set; }

        public LocalApiService Service { get; }

        public int Stoppings { get; private set; }

        public bool HasFollower => _followers is not null;

        public Task Save(Func<GeneralSettings, GeneralSettings> mutate)
        {
            General = mutate(General);
            _followers?.Invoke(this, General);
            return Service.PendingApply.WaitAsync(Budget);
        }

        public async ValueTask DisposeAsync()
        {
            Service.Dispose();
            await _server.DisposeAsync();
            _settings.Dispose();
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static GeneralSettings Enabled(int port) => new() { ApiEnabled = true, ApiPort = port };

    [Fact]
    public async Task Start_WithTheApiOff_LeavesTheServerStopped()
    {
        await using var rig = new Rig(new GeneralSettings());

        rig.Service.Start();
        await rig.Service.PendingApply.WaitAsync(Budget);

        Assert.Equal(ApiServerState.Stopped, rig.Service.Status.State);
        Assert.True(rig.HasFollower);
    }

    [Fact]
    public async Task Start_WithTheApiOn_ListensOnThisComputer_AndASaveTurnsItOff()
    {
        var port = FreePort();
        await using var rig = new Rig(Enabled(port));

        rig.Service.Start();
        await rig.Service.PendingApply.WaitAsync(Budget);

        Assert.True(rig.Service.Status.IsListening);
        Assert.Equal(new[] { $"http://127.0.0.1:{port}" }, rig.Service.Status.Endpoints);

        await rig.Save(general => general with { ApiEnabled = false });

        Assert.Equal(ApiServerState.Stopped, rig.Service.Status.State);
    }

    [Fact]
    public async Task ASaveThatChangesNoApiSetting_DoesNotRestartTheServer()
    {
        await using var rig = new Rig(Enabled(FreePort()));
        rig.Service.Start();
        await rig.Service.PendingApply.WaitAsync(Budget);
        var before = rig.Service.Status;
        var changes = 0;
        rig.Service.StatusChanged += (_, _) => changes++;

        await rig.Save(general => general with { LogLevel = "Debug" });

        Assert.Same(before, rig.Service.Status);
        Assert.Equal(0, changes);
    }

    [Fact]
    public async Task APortAnotherProgramHolds_EndsAsAFailedStatus_AndRetryStartsItOnceThePortIsFree()
    {
        using var squatter = new TcpListener(IPAddress.Loopback, 0);
        squatter.Start();
        var port = ((IPEndPoint)squatter.LocalEndpoint).Port;
        await using var rig = new Rig(Enabled(port));

        // Start itself returns at once and throws nothing: the failure is a status.
        rig.Service.Start();
        await rig.Service.PendingApply.WaitAsync(Budget);

        Assert.Equal(ApiServerState.Failed, rig.Service.Status.State);
        Assert.Contains(port.ToString(System.Globalization.CultureInfo.InvariantCulture), rig.Service.Status.Message, StringComparison.Ordinal);

        squatter.Stop();
        rig.Service.Retry();
        await rig.Service.PendingApply.WaitAsync(Budget);

        Assert.True(rig.Service.Status.IsListening);
    }

    [Fact]
    public async Task BeginStop_ClosesTheScanPort_Unfollows_AndStopsTheServer()
    {
        await using var rig = new Rig(Enabled(FreePort()));
        rig.Service.Start();
        await rig.Service.PendingApply.WaitAsync(Budget);
        Assert.True(rig.Service.Status.IsListening);

        rig.Service.BeginStop();
        rig.Service.BeginStop();

        Assert.True(rig.Service.WaitForStop(Budget));
        Assert.Equal(1, rig.Stoppings);
        Assert.False(rig.HasFollower);
        Assert.Equal(ApiServerState.Stopped, rig.Service.Status.State);

        // Neither a retry nor a second start brings it back once shutdown has begun.
        rig.Service.Retry();
        rig.Service.Start();
        await rig.Service.PendingApply.WaitAsync(Budget);
        Assert.Equal(ApiServerState.Stopped, rig.Service.Status.State);
    }

    [Fact]
    public async Task ASettingsReadThatThrows_LeavesTheServerOff()
    {
        using var settings = new SettingsFixture();
        await using var server = new ApiServer(
            new ApiHostServices
            {
                Database = new DatabaseConnectionString(settings.ConnectionString),
                Settings = settings.Store,
            },
            NullLoggerFactory.Instance);
        using var service = new LocalApiService(
            server,
            () => throw new InvalidOperationException("database is locked"),
            _ => { },
            _ => { });

        service.Start();
        await service.PendingApply.WaitAsync(Budget);

        Assert.Equal(ApiServerState.Stopped, service.Status.State);
    }
}
