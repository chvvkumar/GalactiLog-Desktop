using GalactiLog.Api.Services;
using GalactiLog.Api.V1;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GalactiLog.Api.Endpoints;

// The notes area's routes: the two writes that change what the user wrote. Both need a key that
// may write, and both answer {"status": "ok"}.
internal static class NotesEndpoints
{
    public static void MapNotesEndpoints(this IEndpointRouteBuilder v1)
    {
        v1.MapPut("/targets/{targetId}/notes", async (string targetId, HttpRequest request, INotesApi notes, CancellationToken ct) =>
        {
            var id = V1Params.Id(targetId);
            var body = await V1Params.BodyAsync<V1NotesUpdate>(request, ct);
            await notes.UpdateTargetNotesAsync(id, body.Notes, ct);
            return V1Params.Json(V1Status.Ok);
        }).RequireWriteKey();

        v1.MapPut("/targets/{targetId}/sessions/{date}/notes", async (string targetId, string date, HttpRequest request, INotesApi notes, CancellationToken ct) =>
        {
            var id = V1Params.Id(targetId);
            var night = V1Params.Date(date);
            var body = await V1Params.BodyAsync<V1NotesUpdate>(request, ct);
            await notes.UpdateSessionNotesAsync(id, night, body.Notes, ct);
            return V1Params.Json(V1Status.Ok);
        }).RequireWriteKey();
    }
}
