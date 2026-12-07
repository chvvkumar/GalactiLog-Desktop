using System.Collections.Concurrent;
using GalactiLog.Api.Ports;
using GalactiLog.Api.Services;

namespace GalactiLog.Api.Tests;

// The window's side of the change port, kept as a list of what it was told.
internal sealed class RecordingChangeNotifier : IApiChangeNotifier
{
    private readonly ConcurrentQueue<(Guid TargetId, DateOnly? SessionDate)> _calls = new();

    /// <summary>Set to make every call throw, which the port's contract forbids and an
    /// implementation may do anyway.</summary>
    public bool Throw { get; set; }

    /// <summary>One entry per call; the date is null for a target's own notes.</summary>
    public IReadOnlyList<(Guid TargetId, DateOnly? SessionDate)> Calls => [.. _calls];

    public void TargetNotesChanged(Guid targetId) => Record(targetId, null);

    public void SessionNotesChanged(Guid targetId, DateOnly sessionDate) => Record(targetId, sessionDate);

    private void Record(Guid targetId, DateOnly? sessionDate)
    {
        _calls.Enqueue((targetId, sessionDate));
        if (Throw)
        {
            throw new InvalidOperationException("The window is gone.");
        }
    }
}

// A notes service that accepts anything and touches no database, for the cases whose subject is
// the pipeline in front of the handler.
internal sealed class AcceptingNotesApi : INotesApi
{
    private int _calls;

    public int Calls => _calls;

    public Task UpdateTargetNotesAsync(Guid targetId, string? notes, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        return Task.CompletedTask;
    }

    public Task UpdateSessionNotesAsync(Guid targetId, DateOnly date, string? notes, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        return Task.CompletedTask;
    }
}
