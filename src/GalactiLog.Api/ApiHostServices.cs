using GalactiLog.Api.Ports;
using GalactiLog.Data;

namespace GalactiLog.Api;

/// <summary>
/// What the hosting application hands the server: the database, the settings, and its side of
/// the three ports. The App builds one of these from its own container; a port it leaves out
/// falls back to a default that does nothing.
/// </summary>
public sealed record ApiHostServices
{
    /// <summary>The library database, as every repository takes it.</summary>
    public required DatabaseConnectionString Database { get; init; }

    public required SettingsStore Settings { get; init; }

    public IScanControl Scan { get; init; } = NullScanControl.Instance;

    public IThumbnailSource Thumbnails { get; init; } = NullThumbnailSource.Instance;

    public IApiChangeNotifier Changes { get; init; } = NullApiChangeNotifier.Instance;
}
