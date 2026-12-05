using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace GalactiLog.Api.Pipeline;

/// <summary>Endpoint metadata: the route changes something, so the calling key must be allowed
/// to write. Attached with <see cref="Endpoints.V1Routes.RequireWriteKey{TBuilder}"/>.</summary>
public sealed class WriteKeyRequiredMetadata
{
    public static WriteKeyRequiredMetadata Instance { get; } = new();
}

// Third in the pipeline, and in front of every route there is: nothing this server maps can be
// reached without a key, because the check is not something a route opts into. The port of the
// web application's authenticate_bearer (api/v1/deps.py), in its order:
//
//   1. no bearer token                              401 Missing bearer token
//   2. this address has presented too many bad keys 429 Too many invalid API keys (key not read)
//   3. the key is unknown or revoked                401 Invalid API key, and the miss is counted
//   4. the key is over its request budget           429 Rate limit exceeded
//   5. the route writes and the key may not         403 Write access required
//
// The raw key goes to the verifier and nowhere else: it is not logged, not stored on the
// context and not put in a claim.
internal sealed class ApiKeyAuthMiddleware(RequestDelegate next, IApiKeyVerifier verifier, WindowCounters counters)
{
    private const string Challenge = "Bearer";

    public Task InvokeAsync(HttpContext context)
    {
        if (!TryReadBearer(context.Request.Headers.Authorization.ToString(), out var rawKey))
        {
            return Refuse(context, StatusCodes.Status401Unauthorized, "Missing bearer token", challenge: true);
        }

        // Until a key resolves there is nothing to charge a lookup to but the caller's address.
        // The budget is read before the lookup, so an address that has spent it costs no database
        // read, and charged only on a miss, so a client with a good key never pays into it.
        var badKeyBucket = "badkey:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        if (counters.IsSpent(badKeyBucket, ApiLimits.BadKeysPerClient))
        {
            return Refuse(context, StatusCodes.Status429TooManyRequests, "Too many invalid API keys", challenge: true);
        }

        var caller = verifier.Verify(rawKey);
        if (caller is null)
        {
            counters.Hit(badKeyBucket, ApiLimits.BadKeysPerClient);
            return Refuse(context, StatusCodes.Status401Unauthorized, "Invalid API key", challenge: true);
        }

        if (counters.Hit("key:" + caller.KeyId.ToString("N"), ApiLimits.RequestsPerKey))
        {
            return Refuse(context, StatusCodes.Status429TooManyRequests, "Rate limit exceeded", challenge: false);
        }

        if (!caller.CanWrite && context.GetEndpoint()?.Metadata.GetMetadata<WriteKeyRequiredMetadata>() is not null)
        {
            return Refuse(context, StatusCodes.Status403Forbidden, ApiCallerExtensions.WriteRequired, challenge: false);
        }

        context.SetApiCaller(caller);
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, caller.KeyId.ToString()), new Claim(ClaimTypes.Name, caller.Name)],
            authenticationType: "ApiKey"));
        return next(context);
    }

    // "Bearer <token>", the scheme in any case, as the web reads it.
    internal static bool TryReadBearer(string header, out string rawKey)
    {
        rawKey = "";
        var space = header.IndexOf(' ');
        if (space <= 0 || !header.AsSpan(0, space).Equals("bearer", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        rawKey = header[(space + 1)..].Trim();
        return rawKey.Length > 0;
    }

    private static Task Refuse(HttpContext context, int statusCode, string detail, bool challenge)
    {
        if (challenge)
        {
            context.Response.Headers[HeaderNames.WWWAuthenticate] = Challenge;
        }

        return ApiErrorWriter.WriteAsync(context, statusCode, detail);
    }
}
