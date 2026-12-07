namespace GalactiLog.Core.Wbpp;

/// <summary>Which sources the export window's quick-fill presets may come from, one global setting
/// (<c>wbpp_preset_source</c>). <see cref="Automatic"/> is the default and tries the user's typed
/// value, then the rig's own history, then, for eccentricity only, the fixed ladder.</summary>
public enum PresetSourceMode { Automatic, Entered, History }

/// <summary>Where one resolved preset value came from.</summary>
public enum PresetOrigin { Entered, History, Default }

/// <summary>The three rungs of a preset ladder, in the order the panel lists them.</summary>
public enum PresetStep { Strict, Balanced, Relaxed }

/// <summary>One metric's three thresholds, any of which may be absent. A null step falls through to
/// the next source for that step alone.</summary>
public sealed record PresetLadder(double? Strict, double? Balanced, double? Relaxed)
{
    /// <summary>The ladder with no value at all.</summary>
    public static PresetLadder Empty { get; } = new(null, null, null);

    /// <summary>True when no step holds a value.</summary>
    public bool IsEmpty => Strict is null && Balanced is null && Relaxed is null;

    /// <summary>The value of one step, or null.</summary>
    public double? At(PresetStep step) => step switch
    {
        PresetStep.Strict => Strict,
        PresetStep.Balanced => Balanced,
        PresetStep.Relaxed => Relaxed,
        _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Not a preset step."),
    };
}

/// <summary>The thresholds the user typed in Settings for one rig, per metric. A metric absent from
/// the map has no entered value.</summary>
public sealed record RigPresets(IReadOnlyDictionary<WbppMetric, PresetLadder> Metrics)
{
    /// <summary>No entered value for any metric.</summary>
    public static RigPresets Empty { get; } = new(new Dictionary<WbppMetric, PresetLadder>());

    /// <summary>The metric's entered ladder, <see cref="PresetLadder.Empty"/> when there is none.</summary>
    public PresetLadder For(WbppMetric metric)
        => Metrics.TryGetValue(metric, out var ladder) ? ladder : PresetLadder.Empty;
}

/// <summary>Every rig's typed presets, keyed like <see cref="WbppQualityByRig"/> (the rig label,
/// <see cref="WbppQualityByRig.DefaultRigKey"/> for a rigless selection).</summary>
public sealed record WbppPresetsByRig(IReadOnlyDictionary<string, RigPresets> Rigs)
{
    /// <summary>The rig's typed presets, <see cref="RigPresets.Empty"/> when it has none. A blank
    /// key reads the default slot, as <see cref="WbppQualityByRig.For"/> does.</summary>
    public RigPresets For(string? rigKey)
        => Rigs.TryGetValue(WbppQualityByRig.NormaliseKey(rigKey), out var presets) ? presets : RigPresets.Empty;
}

/// <summary>One (filter, metric) robust summary over the library's LIGHT frames of one rig.
/// <paramref name="Filter"/> is the canonical filter name, null for frames with none.
/// <paramref name="N"/> counts the non-null values and <paramref name="Nights"/> the distinct
/// imaging nights (<c>images.session_date</c>) those values came from.</summary>
public sealed record FilterHistory(
    string? Filter,
    WbppMetric Metric,
    double Median,
    double Mad,
    int N,
    int Nights);

/// <summary>One preset the panel can offer: which rung, the value and where it came from.</summary>
public sealed record ResolvedPreset(PresetStep Step, double Value, PresetOrigin Origin);

/// <summary>The quick-fill presets of the WBPP quality chips. A preset is click-to-fill only: it
/// never seeds a threshold by itself and never derives from the frames under judgment. It comes from
/// the user's typed values for the rig, or from the rig's whole-library history (median plus a
/// multiple of the raw MAD, the same units <c>FrameQuality</c> grades in), or, for eccentricity
/// alone, from the fixed 0.55, 0.65, 0.75 ladder.
///
/// <para>Pure: no database, no Avalonia, no clock. Numbers are compared and rounded
/// culture-independently.</para></summary>
public static class QualityPresets
{
    /// <summary>Strict step: median plus this many raw MADs.</summary>
    public const double StrictMultiplier = 1.5;

    /// <summary>Balanced step: median plus this many raw MADs.</summary>
    public const double BalancedMultiplier = 3.0;

    /// <summary>Relaxed step: median plus this many raw MADs.</summary>
    public const double RelaxedMultiplier = 4.5;

    /// <summary>The fewest non-null values a (filter, metric) needs before its history is offered.</summary>
    public const int MinFrames = 50;

    /// <summary>The fewest distinct imaging nights those values must span.</summary>
    public const int MinNights = 3;

    /// <summary>The steps in display order.</summary>
    public static IReadOnlyList<PresetStep> Steps { get; } = [PresetStep.Strict, PresetStep.Balanced, PresetStep.Relaxed];

    /// <summary>The fixed eccentricity ladder, offered in <see cref="PresetSourceMode.Automatic"/>
    /// only, after the entered and history sources.</summary>
    public static PresetLadder EccentricityDefault { get; } = new(0.55, 0.65, 0.75);

    /// <summary>True when the metric can have history presets: every lower-is-better metric.
    /// Detected stars never does.</summary>
    public static bool HasHistory(WbppMetric metric) => metric != WbppMetric.Stars;

    /// <summary>The multiplier of a step.</summary>
    public static double MultiplierOf(PresetStep step) => step switch
    {
        PresetStep.Strict => StrictMultiplier,
        PresetStep.Balanced => BalancedMultiplier,
        PresetStep.Relaxed => RelaxedMultiplier,
        _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Not a preset step."),
    };

    /// <summary>Whether a typed value is acceptable: finite, HFR, FWHM and RMS above zero,
    /// eccentricity in (0, 1], stars at least zero.</summary>
    public static bool IsValidEntered(WbppMetric metric, double value)
    {
        if (!double.IsFinite(value))
        {
            return false;
        }

        return metric switch
        {
            WbppMetric.Ecc => value > 0 && value <= 1,
            WbppMetric.Stars => value >= 0,
            _ => value > 0,
        };
    }

    /// <summary>True when the summary has enough values over enough nights to be trusted:
    /// <see cref="MinFrames"/> and <see cref="MinNights"/>, and a usable median and MAD.</summary>
    public static bool Qualifies(FilterHistory history)
    {
        ArgumentNullException.ThrowIfNull(history);

        return HasHistory(history.Metric)
            && history.N >= MinFrames
            && history.Nights >= MinNights
            && double.IsFinite(history.Median)
            && double.IsFinite(history.Mad)
            && history.Mad >= 0;
    }

    /// <summary>One filter's history value for a step: median plus the step's multiple of the MAD,
    /// rounded to two decimals half away from zero so it round-trips through
    /// <see cref="QualityFilter.Format"/>.</summary>
    public static double HistoryValue(FilterHistory history, PresetStep step)
    {
        ArgumentNullException.ThrowIfNull(history);

        return Math.Round(history.Median + (MultiplierOf(step) * history.Mad), 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>The history ladder of one metric alone, for the Settings screen's "history would
    /// give" hint: for each step the loosest (largest) value across the qualifying filters. Null
    /// when the metric has no history presets or no filter qualifies. Entries for other metrics are
    /// ignored.</summary>
    public static PresetLadder? HistoryLadder(WbppMetric metric, IReadOnlyList<FilterHistory> history)
    {
        ArgumentNullException.ThrowIfNull(history);

        if (!HasHistory(metric))
        {
            return null;
        }

        double? strict = null;
        double? balanced = null;
        double? relaxed = null;
        foreach (var entry in history)
        {
            if (entry.Metric != metric || !Qualifies(entry))
            {
                continue;
            }

            strict = Loosest(strict, HistoryValue(entry, PresetStep.Strict));
            balanced = Loosest(balanced, HistoryValue(entry, PresetStep.Balanced));
            relaxed = Loosest(relaxed, HistoryValue(entry, PresetStep.Relaxed));
        }

        var ladder = new PresetLadder(strict, balanced, relaxed);
        return ladder.IsEmpty ? null : ladder;
    }

    /// <summary>The presets to offer per metric. Per cell (metric and step): in
    /// <see cref="PresetSourceMode.Automatic"/> the entered value, else the history value, else for
    /// eccentricity the fixed default; in <see cref="PresetSourceMode.Entered"/> the entered value
    /// only; in <see cref="PresetSourceMode.History"/> the history value only. A cell the chosen
    /// sources cannot fill is omitted, and a metric with no cell has no key. Steps come in
    /// strict, balanced, relaxed order. Invalid entered values are ignored.</summary>
    public static IReadOnlyDictionary<WbppMetric, IReadOnlyList<ResolvedPreset>> Resolve(
        PresetSourceMode mode,
        RigPresets? entered,
        IReadOnlyList<FilterHistory> history)
    {
        ArgumentNullException.ThrowIfNull(history);

        var result = new Dictionary<WbppMetric, IReadOnlyList<ResolvedPreset>>();
        foreach (var metric in Enum.GetValues<WbppMetric>())
        {
            var typed = mode == PresetSourceMode.History ? PresetLadder.Empty : entered?.For(metric) ?? PresetLadder.Empty;
            var fromHistory = mode == PresetSourceMode.Entered ? null : HistoryLadder(metric, history);
            var fallback = mode == PresetSourceMode.Automatic && metric == WbppMetric.Ecc ? EccentricityDefault : null;

            var cells = new List<ResolvedPreset>(3);
            foreach (var step in Steps)
            {
                if (typed.At(step) is { } value && IsValidEntered(metric, value))
                {
                    cells.Add(new ResolvedPreset(step, value, PresetOrigin.Entered));
                }
                else if (fromHistory?.At(step) is { } learned && learned > 0)
                {
                    cells.Add(new ResolvedPreset(step, learned, PresetOrigin.History));
                }
                else if (fallback?.At(step) is { } fixedValue)
                {
                    cells.Add(new ResolvedPreset(step, fixedValue, PresetOrigin.Default));
                }
            }

            if (cells.Count > 0)
            {
                result[metric] = cells;
            }
        }

        return result;
    }

    /// <summary>The stored literal of a source mode: <c>automatic</c>, <c>entered</c> or
    /// <c>history</c>.</summary>
    public static string ToStored(PresetSourceMode mode) => mode switch
    {
        PresetSourceMode.Entered => "entered",
        PresetSourceMode.History => "history",
        _ => "automatic",
    };

    /// <summary>The mode a stored literal names, ordinal and case sensitive; anything else,
    /// including null, is <see cref="PresetSourceMode.Automatic"/>.</summary>
    public static PresetSourceMode ParseSource(string? stored) => stored switch
    {
        "entered" => PresetSourceMode.Entered,
        "history" => PresetSourceMode.History,
        _ => PresetSourceMode.Automatic,
    };

    private static double? Loosest(double? current, double candidate)
        => current is { } existing ? Math.Max(existing, candidate) : candidate;
}
