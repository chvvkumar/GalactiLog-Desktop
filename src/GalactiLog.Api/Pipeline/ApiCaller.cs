using GalactiLog.Api;
using Microsoft.AspNetCore.Http;

namespace GalactiLog.Api.Pipeline;

/// <summary>The key a request was made with, once the pipeline has verified it. Carries nothing
/// that authenticates: not the raw key and not its digest.</summary>
/// <param name="KeyId">The key's row id.</param>
/// <param name="Name">The name the user gave the key.</param>
/// <param name="CanWrite">Whether the key may change anything.</param>
public sealed record ApiCaller(Guid KeyId, string Name, bool CanWrite);

/// <summary>
/// The caller of the request being served, for code that has no <see cref="HttpContext"/> in
/// hand: an MCP tool takes this as a parameter and asks it whether the calling key may write.
/// </summary>
/// <remarks>Registered as a singleton in the server's container. It reads the current request
/// through <see cref="IHttpContextAccessor"/>, which is sound because the MCP endpoint runs
/// stateless: a tool call executes inside the HTTP request that carried it.</remarks>
public sealed class ApiCallerAccessor(IHttpContextAccessor http)
{
    /// <summary>The verified caller, or null outside a request.</summary>
    public ApiCaller? Current => http.HttpContext?.GetApiCaller();

    /// <summary>Whether the calling key may write. False outside a request.</summary>
    public bool CanWrite => Current?.CanWrite ?? false;

    /// <summary>Returns the caller when its key may write.</summary>
    /// <exception cref="ApiException">403 <c>Write access required</c> otherwise. From an MCP
    /// tool this reaches the client as a failed tool call carrying that text.</exception>
    public ApiCaller RequireWrite()
        => Current is { CanWrite: true } caller ? caller : throw ApiException.Forbidden(ApiCallerExtensions.WriteRequired);
}

public static class ApiCallerExtensions
{
    internal const string WriteRequired = "Write access required";

    private static readonly object ItemKey = new();

    /// <summary>The caller the pipeline verified for this request, or null before it has.</summary>
    public static ApiCaller? GetApiCaller(this HttpContext context)
        => context.Items.TryGetValue(ItemKey, out var value) ? value as ApiCaller : null;

    internal static void SetApiCaller(this HttpContext context, ApiCaller caller)
        => context.Items[ItemKey] = caller;
}
