using GalactiLog.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GalactiLog.Api.Endpoints;

// The scan area's routes, and the worked example for the other areas: a read that any key may
// make, and a write that is marked as one and answers the web's 202.
internal static class ScanEndpoints
{
    public static void MapScanEndpoints(this IEndpointRouteBuilder v1)
    {
        v1.MapGet("/scan/status", async (IScanApi scan, CancellationToken ct)
            => V1Params.Json(await scan.GetStatusAsync(ct)));

        v1.MapPost("/scan", async (IScanApi scan, CancellationToken ct)
            => V1Params.Json(await scan.StartAsync(ct), StatusCodes.Status202Accepted))
            .RequireWriteKey();
    }
}
