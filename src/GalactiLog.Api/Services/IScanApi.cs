using GalactiLog.Api.V1;

namespace GalactiLog.Api.Services;

/// <summary>The scan area of the API. The contract is <see cref="ITargetsApi"/>'s.</summary>
public interface IScanApi
{
    Task<V1ScanStatus> GetStatusAsync(CancellationToken ct);

    /// <summary>Starts a scan, or records one to follow the scan in flight.</summary>
    /// <exception cref="ApiException">409 with the host's reason when no scan can run.</exception>
    Task<V1ScanAccepted> StartAsync(CancellationToken ct);
}
