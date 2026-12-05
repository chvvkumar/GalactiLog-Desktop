using GalactiLog.Api.Ports;
using GalactiLog.Api.V1;
using Microsoft.Extensions.Logging;

namespace GalactiLog.Api.Services;

// The scan area, and the worked example the other three areas copy: a sealed class behind its
// interface, its dependencies taken as constructor parameters from the server's container, the
// host reached through a port, a V1 record built by hand so that what leaves the API is chosen
// field by field, and ApiException for a refusal.
public sealed class ScanApi(IScanControl scan, ILogger<ScanApi> logger) : IScanApi
{
    public Task<V1ScanStatus> GetStatusAsync(CancellationToken ct)
    {
        var snapshot = scan.GetStatus();
        return Task.FromResult(new V1ScanStatus
        {
            State = snapshot.State,
            Running = snapshot.Running,
            PendingRescan = snapshot.PendingRescan,
            StartedAt = UnixSeconds(snapshot.StartedAt),
            CompletedAt = UnixSeconds(snapshot.CompletedAt),
            Discovered = snapshot.Discovered,
            Total = snapshot.Total,
            Completed = snapshot.Completed,
            Failed = snapshot.Failed,
            Percent = double.IsFinite(snapshot.Percent) ? Math.Clamp(snapshot.Percent, 0, 100) : 0,
            Message = snapshot.Message,
        });
    }

    public Task<V1ScanAccepted> StartAsync(CancellationToken ct)
    {
        var result = scan.RequestScan();
        switch (result.Outcome)
        {
            case ScanRequestOutcome.Started:
                logger.LogInformation("A scan was started through the local API");
                return Task.FromResult(new V1ScanAccepted("started"));
            case ScanRequestOutcome.Queued:
                logger.LogInformation("A scan requested through the local API was queued behind the running one");
                return Task.FromResult(new V1ScanAccepted("queued"));
            default:
                throw ApiException.Conflict(result.Reason ?? "A scan cannot be started right now.");
        }
    }

    private static double? UnixSeconds(DateTimeOffset? instant)
        => instant is { } value ? value.ToUnixTimeMilliseconds() / 1000.0 : null;
}
