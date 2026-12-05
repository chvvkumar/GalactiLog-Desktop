using GalactiLog.Api.V1;
using GalactiLog.Core.Aliases;
using GalactiLog.Core.Metrics;
using GalactiLog.Data.Queries;

namespace GalactiLog.Api.Services.Targets;

/// <summary>
/// The acquisition summary the AstroBin export is built from, as the web's
/// <c>GET /targets/{id}/export</c> reports it (<c>target_detail.export_target</c>). Pure: the
/// frames and the calibration counts come in already read.
/// </summary>
/// <remarks>
/// The web's rules, kept as they are: only a frame with a capture time counts; a row is one
/// night, one stored filter name and one exposure length; a frame with no night is under
/// <c>unknown</c> and one with no filter under <c>Unknown</c>; the filter and the equipment are
/// the stored spellings, not the canonical names, and the AstroBin id is looked up by the
/// canonical name first and the stored name second.
/// </remarks>
internal static class ExportProjection
{
    private const string UnknownNight = "unknown";
    private const string UnknownFilter = "Unknown";

    /// <summary>The frames the export covers: those with a capture time, on the listed nights
    /// when nights are listed. A listed night the target has no frame on selects nothing.</summary>
    public static List<TargetApiFrame> Select(IReadOnlyList<TargetApiFrame> frames, IReadOnlyList<DateOnly>? sessions)
    {
        var nights = sessions?.ToHashSet();
        return
        [
            .. frames.Where(frame => frame.CaptureDate is not null
                && (nights is null || (frame.SessionDate is { } night && nights.Contains(night)))),
        ];
    }

    /// <summary>The stored camera names the calibration counts are restricted to.</summary>
    public static IReadOnlyCollection<string> Cameras(IEnumerable<TargetApiFrame> selected)
        => selected.Select(frame => frame.Camera).Where(camera => !string.IsNullOrEmpty(camera)).Select(camera => camera!)
            .ToHashSet(StringComparer.Ordinal);

    /// <param name="selected">What <see cref="Select"/> returned.</param>
    /// <param name="filterIds"><c>general.astrobin_filter_ids</c>, by filter name.</param>
    public static V1Export Build(
        TargetApiIdentity target,
        IReadOnlyList<TargetApiFrame> selected,
        TargetApiCalibrationCounts calibration,
        IReadOnlyDictionary<string, int> filterIds,
        int? bortle,
        AliasMap map)
    {
        var groups = new Dictionary<(string Night, string Filter, double Exposure), List<TargetApiFrame>>();
        var equipment = new List<V1ExportEquipment>();
        var seenEquipment = new HashSet<(string? Telescope, string? Camera)>();
        foreach (var frame in selected)
        {
            var key = (
                frame.SessionDate is { } night ? V1Values.Night(night) : UnknownNight,
                string.IsNullOrEmpty(frame.FilterUsed) ? UnknownFilter : frame.FilterUsed,
                V1Values.Finite(frame.ExposureTime) ?? 0d);
            if (!groups.TryGetValue(key, out var bucket))
            {
                groups[key] = bucket = [];
            }

            bucket.Add(frame);
            if (seenEquipment.Add((frame.Telescope, frame.Camera)))
            {
                equipment.Add(new V1ExportEquipment { Telescope = frame.Telescope, Camera = frame.Camera });
            }
        }

        var rows = new List<V1ExportRow>(groups.Count);
        var total = 0d;
        foreach (var (key, bucket) in groups
            .OrderBy(group => group.Key.Night, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Filter, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Exposure))
        {
            var integration = key.Exposure * bucket.Count;
            total += integration;
            rows.Add(new V1ExportRow
            {
                Date = key.Night,
                Filter = key.Filter,
                AstrobinFilterId = FilterId(key.Filter, filterIds, map),
                Frames = bucket.Count,
                ExposureSeconds = Math.Round(key.Exposure, 4, MidpointRounding.ToEven),
                TotalSeconds = Math.Round(integration, 1, MidpointRounding.ToEven),
                Gain = Mode(bucket.Select(frame => frame.CameraGain)),

                // The web's round() is to the nearest whole degree, a half going to the even one.
                SensorTemp = Median(bucket, frame => frame.SensorTemp) is { } sensor
                    ? (int)Math.Round(Math.Clamp(sensor, int.MinValue, int.MaxValue), MidpointRounding.ToEven)
                    : null,
                FwhmArcsec = TwoPlaces(Median(bucket, frame => frame.Fwhm)),
                SkyQuality = TwoPlaces(Median(bucket, frame => frame.SkyQuality)),
                AmbientTemp = TwoPlaces(Median(bucket, frame => frame.AmbientTemp)),
            });
        }

        return new V1Export
        {
            TargetName = target.PrimaryName,
            CatalogId = target.CatalogId,
            Equipment = equipment,
            Dates = [.. groups.Keys.Select(key => key.Night).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            Rows = rows,
            Calibration = new V1ExportCalibration
            {
                Darks = calibration.Darks,
                Flats = calibration.Flats,
                Bias = calibration.Bias,
            },
            TotalIntegrationSeconds = V1Values.FiniteOrZero(total),
            Bortle = bortle,
        };
    }

    private static int? FilterId(string filter, IReadOnlyDictionary<string, int> filterIds, AliasMap map)
    {
        if (map.CanonicalFilter(filter) is { } canonical && filterIds.TryGetValue(canonical, out var byCanonical))
        {
            return byCanonical;
        }

        return filterIds.TryGetValue(filter, out var byStored) ? byStored : null;
    }

    // The most common gain of the group; of two equally common, the lower.
    private static int? Mode(IEnumerable<int?> values)
        => values.OfType<int>()
            .GroupBy(value => value)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key)
            .Select(group => (int?)group.Key)
            .FirstOrDefault();

    private static double? Median(IEnumerable<TargetApiFrame> frames, Func<TargetApiFrame, double?> value)
        => V1Values.Finite(Statistics.Median(frames.Select(frame => V1Values.Finite(value(frame)))));

    private static double? TwoPlaces(double? value)
        => value is { } number ? Math.Round(number, 2, MidpointRounding.ToEven) : null;
}
