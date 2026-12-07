using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace GalactiLog.Api.Pipeline;

// Outermost in the pipeline. Whatever goes wrong beneath it leaves as {"detail": "..."}:
// a refusal thrown as ApiException with its own status and text, a malformed or oversized
// request with Kestrel's status, anything else as a 500 whose detail gives nothing away, and a
// bare status with no body (an unknown path, a wrong method) with its reason phrase.
internal sealed class ErrorEnvelopeMiddleware(RequestDelegate next, ILogger<ErrorEnvelopeMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (ApiException refusal)
        {
            await ApiErrorWriter.WriteAsync(context, refusal.StatusCode, refusal.Detail);
            return;
        }
        catch (BadHttpRequestException bad)
        {
            await ApiErrorWriter.WriteAsync(context, bad.StatusCode, ApiErrorWriter.DefaultDetail(bad.StatusCode));
            return;
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The client went away. There is nobody to answer.
            return;
        }
        catch (Exception error)
        {
            // The path, never the query string or a header: neither belongs in a log file. The
            // path arrives percent-decoded, so a caller can put a line break in it; without them
            // it cannot start a line of its own in the log.
            var path = (context.Request.Path.Value ?? string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty);
            logger.LogError(error, "The local API failed serving {Method} {Path}", context.Request.Method, path);
            await ApiErrorWriter.WriteAsync(context, StatusCodes.Status500InternalServerError, "Internal server error");
            return;
        }

        var response = context.Response;
        if (!response.HasStarted && response.StatusCode >= 400 && response.ContentType is null && response.ContentLength is null or 0)
        {
            await ApiErrorWriter.WriteAsync(context, response.StatusCode, ApiErrorWriter.DefaultDetail(response.StatusCode));
        }
    }
}
