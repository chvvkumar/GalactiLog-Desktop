namespace GalactiLog.Data.Queries;

/// <summary>The four orders the local API's target list offers, which are the web application's
/// <c>sort_by</c> values.</summary>
public enum TargetApiSort
{
    Integration,
    LastSession,
    Name,
    Equipment,
}

/// <summary>A <c>targets</c> row as the local API identifies it. Read whether or not the row is
/// merged away, because the API answers the two cases differently.</summary>
/// <param name="ReferenceThumbnailPath">The stored path, which never leaves the process: it is
/// handed to the thumbnail cache and only the bytes are served.</param>
public sealed record TargetApiIdentity(
    Guid Id,
    string PrimaryName,
    string? CatalogId,
    string? CommonName,
    IReadOnlyList<string> Aliases,
    double? Ra,
    double? Dec,
    string? ObjectType,
    bool IsMerged,
    string? ReferenceThumbnailPath);

/// <summary>One target of the local API's list, with its totals over every LIGHT frame.</summary>
/// <param name="FilterTotals">Exposure seconds per canonical filter name. A frame with no filter
/// is in no bucket but still in <paramref name="IntegrationSeconds"/>.</param>
/// <param name="Equipment">The canonical telescope and camera names, each its own entry, in name
/// order: <c>TargetTotals.Equipment</c>'s rule, not the dashboard's rig strings.</param>
public sealed record TargetApiRow(
    TargetApiIdentity Target,
    double IntegrationSeconds,
    int FrameCount,
    DateOnly? FirstSession,
    DateOnly? LastSession,
    IReadOnlyDictionary<string, double> FilterTotals,
    IReadOnlyList<string> Equipment);

/// <summary>One page of <see cref="TargetApiRow"/>. <paramref name="Total"/> counts every
/// resolved, unmerged target with a LIGHT frame (in the night window, when one is given), not
/// the page.</summary>
public sealed record TargetApiPage(IReadOnlyList<TargetApiRow> Rows, int Total);

/// <summary>One LIGHT frame as the local API reports it. Deliberately without the file path, the
/// file name and the raw headers: nothing here can name a place on disk.</summary>
/// <param name="FilterUsed">The stored filter name, not folded through the alias map: the export
/// groups on the stored name and everything else folds it.</param>
/// <param name="ArcsecPerPixel">The frame's plate scale, which the API reports nowhere and uses
/// only to convert an HFR to arcseconds.</param>
/// <param name="RaDeg">The <c>ra_deg</c> column: the pointing the capture software wrote in the
/// header (<c>RA</c>, else <c>OBJCTRA</c>), in degrees, as written. Not a plate solve.</param>
/// <param name="DecDeg">The <c>dec_deg</c> column (<c>DEC</c>, else <c>OBJCTDEC</c>), as
/// <paramref name="RaDeg"/>.</param>
/// <param name="RotatorPosition">The rotator's mechanical angle in degrees (N.I.N.A.'s CSV, else
/// <c>OBJCTROT</c>); null without a rotator.</param>
/// <param name="PierSide">The pier side as N.I.N.A.'s image metadata CSV wrote it.</param>
public sealed record TargetApiFrame(
    Guid Id,
    DateTime? CaptureDate,
    DateOnly? SessionDate,
    string? FilterUsed,
    double? ExposureTime,
    string? Telescope,
    string? Camera,
    double? MedianHfr,
    double? HfrStdev,
    double? Fwhm,
    double? Eccentricity,
    string? EccentricitySource,
    int? DetectedStars,
    double? GuidingRmsArcsec,
    double? GuidingRmsRaArcsec,
    double? GuidingRmsDecArcsec,
    string? GuidingRmsSource,
    double? AduMean,
    double? AduMedian,
    double? AduStdev,
    double? SkyQuality,
    int? CameraGain,
    double? SensorTemp,
    int? FocuserPosition,
    double? FocuserTemp,
    double? AltitudeDeg,
    double? Airmass,
    double? AmbientTemp,
    double? Humidity,
    double? CloudCover,
    double? ArcsecPerPixel,
    double? RaDeg = null,
    double? DecDeg = null,
    double? RotatorPosition = null,
    string? PierSide = null);

/// <summary>One page of a target's frames. <paramref name="Total"/> counts every LIGHT frame of
/// the target (in the night window, when one is given).</summary>
public sealed record TargetApiFramePage(IReadOnlyList<TargetApiFrame> Frames, int Total);

/// <summary>One night of one target: its frames in capture order, its note, and the camera
/// offset its headers record.</summary>
/// <param name="Offset">The <c>OFFSET</c> card of the first frame in capture order that carries
/// one, or null when none does or it is not a number.</param>
public sealed record TargetApiSession(IReadOnlyList<TargetApiFrame> Frames, string? Notes, int? Offset);

/// <summary>Calibration frames in the library, by exact <c>image_type</c>.</summary>
public sealed record TargetApiCalibrationCounts(int Darks, int Flats, int Bias);

/// <summary>One search result: a resolved target, the name that matched and how well.</summary>
/// <param name="Score">1.0 for a name equal to the query once case, spaces, hyphens and
/// underscores are dropped, 0.9 for one that starts with it, 0.8 for one that contains it;
/// otherwise the trigram similarity, at or above <see cref="TargetApiQuery.FuzzyThreshold"/>.</param>
public sealed record TargetApiSearchHit(
    Guid Id,
    string PrimaryName,
    IReadOnlyList<string> Aliases,
    string? MatchedOn,
    double Score);

/// <summary>A target's LIGHT frames on one (telescope, camera, filter) combination. The three
/// names are canonical, folded through the alias map; null where the frames record none.</summary>
/// <param name="IntegrationSeconds">The sum of the frames' exposure times, a missing exposure
/// counting as zero, as the target's totals count it.</param>
public sealed record TargetApiRigTotal(
    string? Telescope,
    string? Camera,
    string? Filter,
    double IntegrationSeconds,
    int FrameCount);
