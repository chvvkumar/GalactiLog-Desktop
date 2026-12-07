namespace GalactiLog.Api.V1;

public sealed record V1Night
{
    public required string Date { get; init; }
    public required double IntegrationSeconds { get; init; }
    public required int Targets { get; init; }
    public required int Frames { get; init; }
}

/// <summary>A desktop addition the web does not have: what one rig captured on one night. The
/// telescope and camera are canonical names, or null where the frames record none.</summary>
public sealed record V1NightRig
{
    public string? Telescope { get; init; }
    public string? Camera { get; init; }
    public required double IntegrationSeconds { get; init; }
    public required int Frames { get; init; }
    public IReadOnlyList<V1NightRigTarget> Targets { get; init; } = [];
}

/// <summary>One target's share of a <see cref="V1NightRig"/>. <c>target_id</c> is null for frames
/// whose object name matched no target; <c>name</c> is then that object name.</summary>
public sealed record V1NightRigTarget
{
    public string? TargetId { get; init; }
    public required string Name { get; init; }
    public required double IntegrationSeconds { get; init; }
    public required int Frames { get; init; }
}

public sealed record V1StatsTotals
{
    public required int Targets { get; init; }
    public required int Frames { get; init; }
    public required double IntegrationSeconds { get; init; }
    public required int Nights { get; init; }
}

public sealed record V1StatsSite
{
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    public int? Bortle { get; init; }
}

public sealed record V1EquipmentCount
{
    public required string Name { get; init; }
    public required int FrameCount { get; init; }
    public double IntegrationSeconds { get; init; }
}

public sealed record V1TopTarget
{
    public required string Name { get; init; }
    public required double IntegrationSeconds { get; init; }
}

public sealed record V1StatsOverview
{
    public required V1StatsTotals Totals { get; init; }
    public IReadOnlyList<V1TopTarget> TopTargets { get; init; } = [];
    public IReadOnlyDictionary<string, double> FilterUsage { get; init; } = new Dictionary<string, double>();
    public IReadOnlyList<V1EquipmentCount> Cameras { get; init; } = [];
    public IReadOnlyList<V1EquipmentCount> Telescopes { get; init; } = [];

    /// <summary>Null unless a latitude or a Bortle class is set, as on the web.</summary>
    public V1StatsSite? Site { get; init; }
}

public sealed record V1GuidingRig
{
    public required string Telescope { get; init; }
    public required int SessionCount { get; init; }
    public required int GatedSessionCount { get; init; }
    public required double GuidedHours { get; init; }
    public double? RmsTotalArcsec { get; init; }
    public double? RmsRaArcsec { get; init; }
    public double? RmsDecArcsec { get; init; }
    public double? RmsTotalFilteredArcsec { get; init; }
    public double? RaDecRatio { get; init; }
    public double? SettleMedianS { get; init; }
    public IReadOnlyList<int> ExposureMsValues { get; init; } = [];
}

public sealed record V1GuidingAltitudeBand
{
    public required string Telescope { get; init; }
    public required string Band { get; init; }
    public required int SessionCount { get; init; }
    public double? RmsTotalArcsec { get; init; }
    public double? RmsRaArcsec { get; init; }
    public double? RmsDecArcsec { get; init; }
}

public sealed record V1Guiding
{
    public required int UnmappedSessionCount { get; init; }
    public IReadOnlyList<V1GuidingRig> Rigs { get; init; } = [];
    public IReadOnlyList<V1GuidingAltitudeBand> AltitudeBands { get; init; } = [];
}

public sealed record V1MosaicSummary
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Notes { get; init; }
    public required int PanelCount { get; init; }
    public required double TotalIntegrationSeconds { get; init; }
    public required int TotalFrames { get; init; }
    public required double CompletionPct { get; init; }
    public string? FirstSession { get; init; }
    public string? LastSession { get; init; }
}

public sealed record V1MosaicPanel
{
    public required string PanelId { get; init; }
    public required string TargetId { get; init; }
    public required string TargetName { get; init; }
    public required string PanelLabel { get; init; }
    public required int SortOrder { get; init; }
    public required V1Position Position { get; init; }
    public required double TotalIntegrationSeconds { get; init; }
    public required int TotalFrames { get; init; }
    public IReadOnlyDictionary<string, double> FilterTotals { get; init; } = new Dictionary<string, double>();
    public string? LastSessionDate { get; init; }
}

public sealed record V1MosaicDetail
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Notes { get; init; }
    public required double TotalIntegrationSeconds { get; init; }
    public required int TotalFrames { get; init; }
    public IReadOnlyList<string> AvailableFilters { get; init; } = [];
    public IReadOnlyList<V1MosaicPanel> Panels { get; init; } = [];
}
