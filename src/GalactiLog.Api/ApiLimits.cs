namespace GalactiLog.Api;

/// <summary>The API's numbers, each the web application's: paging defaults and caps from its
/// routes, the rate limits from its key dependency.</summary>
public static class ApiLimits
{
    public const int DefaultTargetPageSize = 50;
    public const int MaxTargetPageSize = 200;
    public const int DefaultFramePageSize = 200;
    public const int MaxFramePageSize = 1000;
    public const int DefaultSearchLimit = 10;
    public const int MaxSearchLimit = 50;

    /// <summary>Requests one key may make per <see cref="RateWindow"/>.</summary>
    public const int RequestsPerKey = 120;

    /// <summary>Rejected keys one client address may present per <see cref="RateWindow"/> before
    /// every request from it is refused unread.</summary>
    public const int BadKeysPerClient = 30;

    public static readonly TimeSpan RateWindow = TimeSpan.FromSeconds(60);

    /// <summary>The largest request body the server reads. The only bodies are a note and a
    /// JSON-RPC message.</summary>
    public const long MaxRequestBodyBytes = 1024 * 1024;
}
