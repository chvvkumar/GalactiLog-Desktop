using Microsoft.AspNetCore.Http;

namespace GalactiLog.Api.Pipeline;

// Second in the pipeline, ahead of the key check: a request addressed to a name this server
// does not answer to, or sent by a page from elsewhere, is refused before its key is looked at.
internal sealed class HostOriginMiddleware(RequestDelegate next, HostRules rules)
{
    public Task InvokeAsync(HttpContext context)
    {
        if (!rules.IsAllowedHost(context.Request.Host.Host))
        {
            return ApiErrorWriter.WriteAsync(context, StatusCodes.Status403Forbidden, "Host not allowed");
        }

        // An Origin header sent twice is nothing a real client does; ToString would join the two
        // with a comma, which fails the parse and is refused.
        if (!rules.IsAllowedOrigin(context.Request.Headers.Origin.ToString()))
        {
            return ApiErrorWriter.WriteAsync(context, StatusCodes.Status403Forbidden, "Origin not allowed");
        }

        return next(context);
    }
}
