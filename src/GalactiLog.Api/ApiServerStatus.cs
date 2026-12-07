namespace GalactiLog.Api;

public enum ApiServerState
{
    /// <summary>Not running: never started, switched off or stopped.</summary>
    Stopped,

    /// <summary>Accepting requests on <see cref="ApiServerStatus.Endpoints"/>.</summary>
    Listening,

    /// <summary>Asked to run and could not. <see cref="ApiServerStatus.Message"/> says why.</summary>
    Failed,
}

/// <summary>What the server is doing, for a settings page to show.</summary>
/// <param name="Endpoints">The base addresses it answers on, such as
/// <c>http://127.0.0.1:8473</c>; empty unless listening.</param>
/// <param name="Message">While failed, the reason. While listening, null, or a warning that the
/// extra address could not be used and the server is on this computer only.</param>
public sealed record ApiServerStatus(ApiServerState State, IReadOnlyList<string> Endpoints, string? Message = null)
{
    public static ApiServerStatus Stopped { get; } = new(ApiServerState.Stopped, []);

    public static ApiServerStatus Failed(string reason) => new(ApiServerState.Failed, [], reason);

    public bool IsListening => State == ApiServerState.Listening;
}
