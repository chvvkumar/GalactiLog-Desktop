namespace GalactiLog.Api.V1;

public record V1TargetSummary
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public IReadOnlyList<string> OtherNames { get; init; } = [];
    public string? CatalogId { get; init; }
    public string? CommonName { get; init; }
    public required V1Position Position { get; init; }
    public string? ObjectType { get; init; }
    public required double TotalIntegrationSeconds { get; init; }
    public required int TotalFrames { get; init; }

    /// <summary>Seconds of integration per filter, keyed by the filter's display name.</summary>
    public IReadOnlyDictionary<string, double> FilterTotals { get; init; } = new Dictionary<string, double>();
    public IReadOnlyList<string> Equipment { get; init; } = [];
    public string? FirstNight { get; init; }
    public string? LastNight { get; init; }
}

public sealed record V1TargetPage
{
    public required IReadOnlyList<V1TargetSummary> Items { get; init; }
    public required int Page { get; init; }
    public required int PageSize { get; init; }
    public required int Total { get; init; }

    /// <summary>The web's <c>totals_scope</c>: <c>all_frames</c> when each target's totals cover
    /// all its frames, <c>matching_frames</c> when a night window narrowed them to the frames in
    /// it.</summary>
    public string TotalsScope { get; init; } = AllFrames;

    public const string AllFrames = "all_frames";
    public const string MatchingFrames = "matching_frames";
}

public sealed record V1TargetDetail : V1TargetSummary
{
    public string? Constellation { get; init; }
    public double? VMag { get; init; }
    public double? SurfaceBrightness { get; init; }
    public double? DistancePc { get; init; }
    public double? SizeMajor { get; init; }
    public double? SizeMinor { get; init; }
    public double? PositionAngle { get; init; }
    public int SessionCount { get; init; }
    public IReadOnlyList<string> FiltersUsed { get; init; } = [];
    public double? AvgHfr { get; init; }
    public double? AvgHfrArcsec { get; init; }
    public double? AvgFwhmArcsec { get; init; }
    public double? AvgEccentricity { get; init; }
    public double? AvgGuidingRmsArcsec { get; init; }
    public double? AvgDetectedStars { get; init; }
    public string? CatalogDescription { get; init; }
    public string? CatalogNotes { get; init; }
    public string? Notes { get; init; }

    /// <summary>A desktop addition the web does not have: the integration split by canonical
    /// telescope, camera and filter, so one rig's totals can be told from another's. The
    /// entries' seconds and frames sum to the target's totals.</summary>
    public IReadOnlyList<V1RigTotal>? RigTotals { get; init; }

    // Desktop additions, not in the web's v1: the integration the app's frame grade keeps. A
    // frame counts unless its row score falls in the reject band, so an ungraded frame counts.

    /// <summary>Seconds of every frame not graded reject.</summary>
    public double? UsableIntegrationSeconds { get; init; }

    /// <summary>The count of frames not graded reject.</summary>
    public int? UsableFrames { get; init; }

    /// <summary>Seconds of frames not graded reject per filter, keyed as
    /// <see cref="V1TargetSummary.FilterTotals"/> is.</summary>
    public IReadOnlyDictionary<string, double>? UsableFilterTotals { get; init; }

    /// <summary>The count of frames not graded reject per filter, keyed as
    /// <see cref="V1TargetSummary.FilterTotals"/> is.</summary>
    public IReadOnlyDictionary<string, int>? UsableFilterFrames { get; init; }
}

/// <summary>A target's light frames on one telescope, camera and filter. Each name is the
/// canonical one, as the target's equipment and filter totals name it, or null where the frames
/// record none.</summary>
public sealed record V1RigTotal
{
    public string? Telescope { get; init; }
    public string? Camera { get; init; }
    public string? Filter { get; init; }
    public required double IntegrationSeconds { get; init; }
    public required int Frames { get; init; }
}

public sealed record V1SessionSummary
{
    public required string Date { get; init; }
    public required int Frames { get; init; }
    public required double IntegrationSeconds { get; init; }
    public IReadOnlyList<string> Filters { get; init; } = [];
    public IReadOnlyList<string> Equipment { get; init; } = [];
}

public sealed record V1SessionFilter
{
    public required string Filter { get; init; }
    public required int Frames { get; init; }
    public required double IntegrationSeconds { get; init; }
    public double? ExposureSeconds { get; init; }
    public double? MedianHfr { get; init; }
    public double? MedianEccentricity { get; init; }
}

public sealed record V1SessionDetail
{
    public required string TargetName { get; init; }
    public required string Date { get; init; }
    public required int Frames { get; init; }
    public required double IntegrationSeconds { get; init; }

    /// <summary>Keyed by role, as the web keys it (<c>telescope</c>, <c>camera</c>); a role with
    /// nothing recorded maps to null.</summary>
    public IReadOnlyDictionary<string, string?> Equipment { get; init; } = new Dictionary<string, string?>();
    public IReadOnlyList<V1SessionFilter> Filters { get; init; } = [];
    public int? Gain { get; init; }
    public int? Offset { get; init; }
    public double? SensorTemp { get; init; }
    public IReadOnlyList<double> ExposureSeconds { get; init; } = [];
    public string? FirstFrameTime { get; init; }
    public string? LastFrameTime { get; init; }
    public double? MedianHfr { get; init; }
    public double? HfrArcsec { get; init; }

    /// <summary>Arcseconds as stored; never plate-scaled.</summary>
    public double? FwhmArcsec { get; init; }
    public double? MedianEccentricity { get; init; }
    public double? MedianDetectedStars { get; init; }
    public double? MedianGuidingRmsArcsec { get; init; }
    public double? MedianAirmass { get; init; }
    public double? MedianAmbientTemp { get; init; }
    public double? MedianHumidity { get; init; }
    public double? MedianCloudCover { get; init; }
    public string? Notes { get; init; }
}

public sealed record V1Frame
{
    public required string Id { get; init; }
    public string? CaptureTime { get; init; }
    public string? SessionDate { get; init; }
    public string? Filter { get; init; }
    public double? ExposureSeconds { get; init; }
    public string? Telescope { get; init; }
    public string? Camera { get; init; }
    public double? Hfr { get; init; }
    public double? HfrStdev { get; init; }

    /// <summary>Arcseconds as stored (N.I.N.A. session metadata). Never rescaled.</summary>
    public double? FwhmArcsec { get; init; }
    public double? Eccentricity { get; init; }
    public string? EccentricitySource { get; init; }
    public int? StarCount { get; init; }
    public double? GuidingRmsArcsec { get; init; }
    public double? GuidingRmsRaArcsec { get; init; }
    public double? GuidingRmsDecArcsec { get; init; }
    public string? GuidingRmsSource { get; init; }
    public double? AduMean { get; init; }
    public double? AduMedian { get; init; }
    public double? AduStdev { get; init; }
    public double? SkyQuality { get; init; }
    public int? Gain { get; init; }
    public double? SensorTemp { get; init; }
    public int? FocuserPosition { get; init; }
    public double? FocuserTemp { get; init; }
    public double? AltitudeDeg { get; init; }
    public double? Airmass { get; init; }
    public double? AmbientTemp { get; init; }
    public double? Humidity { get; init; }
    public double? CloudCover { get; init; }

    // Not in the web's Frame: the desktop's additions, so a client can tell framings apart.

    /// <summary>Degrees, 0 to 360: the pointing the capture software wrote in the header
    /// (<c>RA</c>, else <c>OBJCTRA</c>), stored as written. Not a plate solve and not
    /// precessed.</summary>
    public double? RaDeg { get; init; }

    /// <summary>Degrees, -90 to 90 (<c>DEC</c>, else <c>OBJCTDEC</c>), as <see cref="RaDeg"/>.</summary>
    public double? DecDeg { get; init; }

    /// <summary>Degrees: the rotator's mechanical angle, not the sky position angle. Null
    /// without a rotator.</summary>
    public double? RotatorPosition { get; init; }

    /// <summary>The mount's pier side as the capture software recorded it (for example
    /// <c>East</c> or <c>West</c>).</summary>
    public string? PierSide { get; init; }

    // Desktop additions, not in the web's v1: the grade the app's frame table shows.

    /// <summary>The band of <see cref="GradeScore"/>: <c>better</c>, <c>neutral</c>,
    /// <c>watch</c> or <c>reject</c>; null when the frame is ungraded.</summary>
    public string? GradeBand { get; init; }

    /// <summary>The row score, 0 to 100, higher is better; null when the frame is
    /// ungraded.</summary>
    public double? GradeScore { get; init; }
}

public sealed record V1FramePage
{
    public required IReadOnlyList<V1Frame> Items { get; init; }
    public required int Page { get; init; }
    public required int PageSize { get; init; }
    public required int Total { get; init; }
}

public sealed record V1SearchHit
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public IReadOnlyList<string> OtherNames { get; init; } = [];
    public string? Match { get; init; }
    public double Score { get; init; } = 1.0;
}

public sealed record V1ExportRow
{
    public required string Date { get; init; }
    public required string Filter { get; init; }
    public int? AstrobinFilterId { get; init; }
    public required int Frames { get; init; }
    public required double ExposureSeconds { get; init; }
    public required double TotalSeconds { get; init; }
    public int? Gain { get; init; }
    public int? SensorTemp { get; init; }
    public double? FwhmArcsec { get; init; }
    public double? SkyQuality { get; init; }
    public double? AmbientTemp { get; init; }
}

public sealed record V1ExportEquipment
{
    public string? Telescope { get; init; }
    public string? Camera { get; init; }
}

public sealed record V1ExportCalibration
{
    public required int Darks { get; init; }
    public required int Flats { get; init; }
    public required int Bias { get; init; }
}

public sealed record V1Export
{
    public required string TargetName { get; init; }
    public string? CatalogId { get; init; }
    public IReadOnlyList<V1ExportEquipment> Equipment { get; init; } = [];
    public IReadOnlyList<string> Dates { get; init; } = [];
    public IReadOnlyList<V1ExportRow> Rows { get; init; } = [];
    public required V1ExportCalibration Calibration { get; init; }
    public required double TotalIntegrationSeconds { get; init; }
    public int? Bortle { get; init; }
}

/// <summary>A thumbnail's bytes with their media type. Not a JSON model: the route streams it.</summary>
public sealed record V1Thumbnail(byte[] Bytes, string ContentType = "image/jpeg");
