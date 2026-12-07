namespace GalactiLog.Api.Ports;

/// <summary>
/// The thumbnail cache as the API sees it. The App implements this over its own cache, which
/// knows where the cache directory is and refuses a path that leaves it.
/// </summary>
/// <remarks>Called on a request thread of the API server, possibly concurrently.</remarks>
public interface IThumbnailSource
{
    /// <summary>The bytes of a stored JPEG, or null when it is missing, unreadable or outside the
    /// cache. Never throws for a path it does not like.</summary>
    /// <param name="storedPath">A path exactly as the database stores it:
    /// <c>images.thumbnail_path</c> or <c>targets.reference_thumbnail_path</c>.</param>
    byte[]? ReadBytes(string storedPath);
}

/// <summary>The port's default: there is no thumbnail for anything.</summary>
public sealed class NullThumbnailSource : IThumbnailSource
{
    public static NullThumbnailSource Instance { get; } = new();

    public byte[]? ReadBytes(string storedPath) => null;
}
