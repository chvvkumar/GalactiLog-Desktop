using GalactiLog.Data.Repositories;

namespace GalactiLog.Api.Pipeline;

/// <summary>Turns a presented bearer token into a caller. The pipeline's one question of the key
/// store, behind an interface so the pipeline can be exercised without a database.</summary>
public interface IApiKeyVerifier
{
    /// <summary>The caller a raw key belongs to, or null when it is unknown or revoked. Called on
    /// a request thread, possibly concurrently.</summary>
    ApiCaller? Verify(string rawKey);
}

/// <summary>The verifier the server uses: the <c>api_keys</c> table.</summary>
public sealed class RepositoryApiKeyVerifier(ApiKeyRepository keys) : IApiKeyVerifier
{
    public ApiCaller? Verify(string rawKey)
        => keys.Verify(rawKey) is { } key ? new ApiCaller(key.Id, key.Name, key.CanWrite) : null;
}
