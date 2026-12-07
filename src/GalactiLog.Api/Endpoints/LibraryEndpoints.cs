using GalactiLog.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GalactiLog.Api.Endpoints;

// The library area's routes: nights, stats, guiding and mosaics.
internal static class LibraryEndpoints
{
    public static void MapLibraryEndpoints(this IEndpointRouteBuilder v1)
    {
        v1.MapGet("/nights", async (HttpRequest request, ILibraryApi library, CancellationToken ct)
            => V1Params.Json(await library.ListNightsAsync(V1Params.OptionalInt(request, "year"), ct)));

        v1.MapGet("/stats", async (ILibraryApi library, CancellationToken ct)
            => V1Params.Json(await library.GetStatsAsync(ct)));

        v1.MapGet("/guiding", async (ILibraryApi library, CancellationToken ct)
            => V1Params.Json(await library.GetGuidingAsync(ct)));

        v1.MapGet("/mosaics", async (ILibraryApi library, CancellationToken ct)
            => V1Params.Json(await library.ListMosaicsAsync(ct)));

        v1.MapGet("/mosaics/{mosaicId}", async (string mosaicId, ILibraryApi library, CancellationToken ct)
            => V1Params.Json(await library.GetMosaicAsync(V1Params.Id(mosaicId, "mosaic_id"), ct)));
    }
}
