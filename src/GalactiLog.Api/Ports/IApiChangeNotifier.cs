namespace GalactiLog.Api.Ports;

/// <summary>
/// How a write made through the API reaches the open window. The notes routes call this after
/// their write has committed; the App implements it by posting a refresh to its UI thread.
/// </summary>
/// <remarks>Called on a request thread of the API server. An implementation must return quickly
/// and must not throw: the write it reports has already happened.</remarks>
public interface IApiChangeNotifier
{
    /// <summary>A target's notes were written or cleared.</summary>
    void TargetNotesChanged(Guid targetId);

    /// <summary>One night's notes for a target were written or cleared.</summary>
    void SessionNotesChanged(Guid targetId, DateOnly sessionDate);
}

/// <summary>The port's default: nobody is listening.</summary>
public sealed class NullApiChangeNotifier : IApiChangeNotifier
{
    public static NullApiChangeNotifier Instance { get; } = new();

    public void TargetNotesChanged(Guid targetId) { }

    public void SessionNotesChanged(Guid targetId, DateOnly sessionDate) { }
}
