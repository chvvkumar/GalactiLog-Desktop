using GalactiLog.Api.V1;
using GalactiLog.Core.Aliases;
using GalactiLog.Core.Metrics;
using GalactiLog.Data.Queries;

namespace GalactiLog.Api.Services.Targets;

/// <summary>
/// One night of one target as the web's <c>GET /targets/{id}/sessions/{date}</c> reports it
/// (<c>target_detail.get_session_detail</c>, projected by <c>routes.get_target_session</c>).
/// Pure: the frames come in already read and in capture order.
/// </summary>
/// <remarks>
/// Every figure is a median over the frames that carry the value, the web's
/// <c>statistics.median</c>. The eccentricity medians pool every frame, as the web's do; the
/// session pane of the desktop pools the night's modal source only, so on a night whose frames
/// mix sources the two can differ.
/// </remarks>
internal static class SessionProjection
{
    /// <param name="frames">The night's LIGHT frames in capture order. Not empty.</param>
    public static V1SessionDetail Build(
        string targetName,
        DateOnly date,
        IReadOnlyList<TargetApiFrame> frames,
        string? notes,
        int? offset,
        AliasMap map)
    {
        var first = frames[0];
        var last = frames[^1];

        return new V1SessionDetail
        {
            TargetName = targetName,
            Date = V1Values.Night(date),
            Frames = frames.Count,
            IntegrationSeconds = V1Values.FiniteOrZero(frames.Sum(frame => frame.ExposureTime ?? 0d)),

            // The first frame's rig, as the web reports it; a role with nothing recorded is null.
            Equipment = new Dictionary<string, string?>
            {
                ["camera"] = map.CanonicalCamera(first.Camera),
                ["telescope"] = map.CanonicalTelescope(first.Telescope),
            },
            Filters = Filters(frames, map),
            Gain = first.CameraGain,
            Offset = offset,
            SensorTemp = Median(frames, frame => frame.SensorTemp),
            ExposureSeconds =
            [
                .. frames.Select(frame => V1Values.Finite(frame.ExposureTime)).OfType<double>().Distinct().Order(),
            ],
            FirstFrameTime = V1Values.CaptureTime(first.CaptureDate),
            LastFrameTime = V1Values.CaptureTime(last.CaptureDate),
            MedianHfr = Median(frames, frame => frame.MedianHfr),
            HfrArcsec = Median(frames, HfrArcsec),

            // fwhm is arcseconds at rest and never passes through the plate scale.
            FwhmArcsec = Median(frames, frame => frame.Fwhm),
            MedianEccentricity = Median(frames, frame => frame.Eccentricity),
            MedianDetectedStars = Median(frames, frame => frame.DetectedStars),
            MedianGuidingRmsArcsec = Median(frames, frame => frame.GuidingRmsArcsec),
            MedianAirmass = Median(frames, frame => frame.Airmass),
            MedianAmbientTemp = Median(frames, frame => frame.AmbientTemp),
            MedianHumidity = Median(frames, frame => frame.Humidity),
            MedianCloudCover = Median(frames, frame => frame.CloudCover),
            Notes = notes,
        };
    }

    /// <summary>A frame's HFR in arcseconds, or null when it has no HFR or no usable plate
    /// scale: such a frame is left out of the median rather than compared in pixels.</summary>
    public static double? HfrArcsec(TargetApiFrame frame)
        => frame is { MedianHfr: { } hfr, ArcsecPerPixel: > 0 and var scale } ? hfr * scale : null;

    // One row per canonical filter and exposure length, in filter then exposure order. A frame
    // with no filter is in no row.
    private static List<V1SessionFilter> Filters(IReadOnlyList<TargetApiFrame> frames, AliasMap map)
    {
        var groups = new Dictionary<(string Filter, double? Exposure), List<TargetApiFrame>>(FilterExposureComparer.Instance);
        foreach (var frame in frames)
        {
            if (map.CanonicalFilter(frame.FilterUsed) is not { } filter)
            {
                continue;
            }

            var key = (filter, frame.ExposureTime);
            if (!groups.TryGetValue(key, out var bucket))
            {
                groups[key] = bucket = [];
            }

            bucket.Add(frame);
        }

        return
        [
            .. groups
                .OrderBy(group => group.Key.Filter, StringComparer.Ordinal)
                .ThenBy(group => group.Key.Exposure ?? 0d)
                .Select(group => new V1SessionFilter
                {
                    Filter = group.Key.Filter,
                    Frames = group.Value.Count,
                    IntegrationSeconds = V1Values.FiniteOrZero(group.Value.Sum(frame => frame.ExposureTime ?? 0d)),
                    ExposureSeconds = V1Values.Finite(group.Key.Exposure),
                    MedianHfr = Median(group.Value, frame => frame.MedianHfr),
                    MedianEccentricity = Median(group.Value, frame => frame.Eccentricity),
                }),
        ];
    }

    private static double? Median(IEnumerable<TargetApiFrame> frames, Func<TargetApiFrame, double?> value)
        => V1Values.Finite(Statistics.Median(frames.Select(frame => V1Values.Finite(value(frame)))));

    // Two stored spellings of one filter that differ only in case are one filter everywhere else
    // in the desktop, so they are one row here.
    private sealed class FilterExposureComparer : IEqualityComparer<(string Filter, double? Exposure)>
    {
        public static FilterExposureComparer Instance { get; } = new();

        public bool Equals((string Filter, double? Exposure) x, (string Filter, double? Exposure) y)
            => string.Equals(x.Filter, y.Filter, StringComparison.OrdinalIgnoreCase)
                && Nullable.Equals(x.Exposure, y.Exposure);

        public int GetHashCode((string Filter, double? Exposure) key)
            => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(key.Filter), key.Exposure);
    }
}
