namespace GalactiLog.Api.V1;

public sealed record V1ScanStatus
{
    public required string State { get; init; }
    public required bool Running { get; init; }
    public bool PendingRescan { get; init; }

    /// <summary>Unix seconds, as the web reports it.</summary>
    public double? StartedAt { get; init; }

    /// <summary>Unix seconds.</summary>
    public double? CompletedAt { get; init; }
    public int Discovered { get; init; }
    public int Total { get; init; }
    public int Completed { get; init; }
    public int Failed { get; init; }
    public double Percent { get; init; }
    public string Message { get; init; } = "";
}

/// <summary><c>started</c> when the call began a scan, <c>queued</c> when one was already running
/// and a rescan was recorded to follow it.</summary>
public sealed record V1ScanAccepted(string Status);
