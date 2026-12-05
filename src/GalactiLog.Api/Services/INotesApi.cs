namespace GalactiLog.Api.Services;

/// <summary>
/// The notes area of the API: the two writes that change what the user wrote. The contract is
/// <see cref="ITargetsApi"/>'s, and after a write has committed an implementation tells
/// <see cref="Ports.IApiChangeNotifier"/>, so an open window shows it.
/// </summary>
public interface INotesApi
{
    /// <summary>Replaces a target's notes. Null or empty clears them.</summary>
    /// <exception cref="ApiException">404 <c>Target not found</c>.</exception>
    Task UpdateTargetNotesAsync(Guid targetId, string? notes, CancellationToken ct);

    /// <summary>Replaces one night's notes for a target. Null or empty removes the note.</summary>
    /// <exception cref="ApiException">404 <c>Target not found</c>.</exception>
    Task UpdateSessionNotesAsync(Guid targetId, DateOnly date, string? notes, CancellationToken ct);
}
