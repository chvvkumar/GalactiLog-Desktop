using GalactiLog.Api.Ports;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GalactiLog.App.Services;

/// <summary>
/// The thumbnail cache as the local API sees it. A stored path becomes bytes through
/// <see cref="ThumbnailCache.ReadBytes"/> and nothing else, so the one rule about which files a
/// stored path may reach (under the cache root, resolved by <c>AppWriter</c>) is the rule a
/// request is held to as well. Never renders: a thumbnail that is not on disk is null.
/// </summary>
/// <remarks>Called on request threads, possibly concurrently. The cache is thread-safe, and a
/// read takes none of its render permits.</remarks>
/// <param name="readBytes">Normally <c>ThumbnailCache.ReadBytes</c>.</param>
public sealed class ApiThumbnailSource(Func<string, byte[]?> readBytes, ILogger? logger = null) : IThumbnailSource
{
    private readonly ILogger _logger = logger ?? NullLogger.Instance;

    /// <inheritdoc />
    public byte[]? ReadBytes(string storedPath)
    {
        if (string.IsNullOrWhiteSpace(storedPath))
        {
            return null;
        }

        try
        {
            return readBytes(storedPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Deleted between the existence check and the read, held open by another program, or
            // a stored path that is not a path at all. To a client each is a missing thumbnail.
            _logger.LogDebug(ex, "A stored thumbnail could not be read for the local API: {Path}", storedPath);
            return null;
        }
    }
}
