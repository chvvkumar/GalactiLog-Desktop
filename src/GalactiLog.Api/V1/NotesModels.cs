namespace GalactiLog.Api.V1;

/// <summary>The body of the two notes routes. A null or empty <see cref="Notes"/> clears the
/// note, as on the web.</summary>
public sealed record V1NotesUpdate
{
    public string? Notes { get; init; }
}
