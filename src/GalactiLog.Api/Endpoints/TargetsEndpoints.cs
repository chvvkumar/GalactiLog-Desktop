using GalactiLog.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GalactiLog.Api.Endpoints;

// The targets area's routes. Each handler reads and validates its parameters, calls
// ITargetsApi and writes what comes back; nothing else belongs here.
internal static class TargetsEndpoints
{
    public static void MapTargetsEndpoints(this IEndpointRouteBuilder v1)
    {
        v1.MapGet("/targets", async (HttpRequest request, ITargetsApi targets, CancellationToken ct) =>
        {
            var page = V1Params.Int(request, "page", 1, min: 1);
            var pageSize = V1Params.Int(request, "page_size", ApiLimits.DefaultTargetPageSize, min: 1, max: ApiLimits.MaxTargetPageSize);
            var sortBy = V1Params.Choice(request, "sort_by", "integration", "integration", "lastSession", "name", "equipment") switch
            {
                "lastSession" => TargetSort.LastSession,
                "name" => TargetSort.Name,
                "equipment" => TargetSort.Equipment,
                _ => TargetSort.Integration,
            };
            var descending = V1Params.Choice(request, "sort_dir", "desc", "asc", "desc") == "desc";

            // The web's date_from / date_to. Like the web, a window whose ends are crossed is not
            // refused; it selects no frame and so lists no target.
            var nights = new NightRange(OptionalNight(request, "date_from"), OptionalNight(request, "date_to"));

            return V1Params.Json(await targets.ListAsync(new TargetListQuery(page, pageSize, sortBy, descending, nights), ct));
        });

        v1.MapGet("/targets/{targetId}", async (string targetId, ITargetsApi targets, CancellationToken ct)
            => V1Params.Json(await targets.GetAsync(V1Params.Id(targetId), ct)));

        v1.MapGet("/targets/{targetId}/sessions", async (string targetId, ITargetsApi targets, CancellationToken ct)
            => V1Params.Json(await targets.ListSessionsAsync(V1Params.Id(targetId), ct)));

        v1.MapGet("/targets/{targetId}/sessions/{date}", async (string targetId, string date, ITargetsApi targets, CancellationToken ct)
            => V1Params.Json(await targets.GetSessionAsync(V1Params.Id(targetId), V1Params.Date(date), ct)));

        v1.MapGet("/targets/{targetId}/frames", async (string targetId, HttpRequest request, ITargetsApi targets, CancellationToken ct) =>
        {
            var id = V1Params.Id(targetId);
            var page = V1Params.Int(request, "page", 1, min: 1);
            var pageSize = V1Params.Int(request, "page_size", ApiLimits.DefaultFramePageSize, min: 1, max: ApiLimits.MaxFramePageSize);
            return V1Params.Json(await targets.ListFramesAsync(id, page, pageSize, NightRange.All, ct));
        });

        v1.MapGet("/targets/{targetId}/export", async (string targetId, HttpRequest request, ITargetsApi targets, CancellationToken ct)
            => V1Params.Json(await targets.ExportAsync(V1Params.Id(targetId), SessionFilter(request), ct)));

        v1.MapGet("/targets/{targetId}/thumbnail", async (string targetId, ITargetsApi targets, CancellationToken ct) =>
        {
            var thumbnail = await targets.GetThumbnailAsync(V1Params.Id(targetId), ct);
            return Results.Bytes(thumbnail.Bytes, thumbnail.ContentType);
        });

        v1.MapGet("/search", async (HttpRequest request, ITargetsApi targets, CancellationToken ct) =>
        {
            var q = V1Params.RequiredString(request, "q");
            var limit = V1Params.Int(request, "limit", ApiLimits.DefaultSearchLimit, min: 1, max: ApiLimits.MaxSearchLimit);
            return V1Params.Json(await targets.SearchAsync(q, limit, ct));
        });
    }

    // An optional night parameter. Absent or empty is no bound, as the web's `if date_from:`
    // reads it; anything else that is not a calendar date is the web's 400.
    private static DateOnly? OptionalNight(HttpRequest request, string name)
    {
        var raw = V1Params.OptionalString(request, name);
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        return V1Params.TryDate(raw, out var night)
            ? night
            : throw ApiException.BadRequest($"{name} must be YYYY-MM-DD");
    }

    // ?sessions=2026-03-01,2026-03-02 selects nights; absent or empty selects all of them. The
    // web matches the listed strings against the nights it has, so an entry that is not a date
    // selects nothing rather than failing the request, and it is dropped here for the same end.
    private static IReadOnlyList<DateOnly>? SessionFilter(HttpRequest request)
    {
        var raw = V1Params.OptionalString(request, "sessions");
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        var dates = new List<DateOnly>();
        foreach (var part in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (V1Params.TryDate(part, out var date))
            {
                dates.Add(date);
            }
        }

        return dates;
    }
}
