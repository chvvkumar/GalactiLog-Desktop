using GalactiLog.Api.V1;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;

namespace GalactiLog.Api.Pipeline;

// The one place a refusal is written, so every one of them has the same body.
internal static class ApiErrorWriter
{
    /// <summary>Writes <c>{"detail": ...}</c> with the status, unless the response has already
    /// begun. Headers set before the call, such as a challenge, are kept.</summary>
    public static Task WriteAsync(HttpContext context, int statusCode, string detail)
    {
        if (context.Response.HasStarted)
        {
            return Task.CompletedTask;
        }

        context.Response.StatusCode = statusCode;
        return context.Response.WriteAsJsonAsync(new V1Error(detail), ApiJson.Options, context.RequestAborted);
    }

    /// <summary>The detail for a status that arrived with no body of its own: the reason phrase,
    /// which is what the web application answers for an unknown path or method.</summary>
    public static string DefaultDetail(int statusCode)
    {
        var phrase = ReasonPhrases.GetReasonPhrase(statusCode);
        return phrase.Length > 0 ? phrase : "Error";
    }
}
