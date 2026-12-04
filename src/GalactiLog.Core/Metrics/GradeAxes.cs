namespace GalactiLog.Core.Metrics;

/// <summary>
/// The axes of spec 12.4's row score a user can leave out of it: the signal axis read from the
/// star count, the sharpness axis read from HFR and the roundness axis read from eccentricity.
/// </summary>
/// <remarks>
/// A selection always holds at least one axis. <see cref="None"/> exists because a flags enum has
/// a zero, and nothing stores it or grades with it: <see cref="GradeAxesText.Parse"/> answers null
/// for an empty selection and the callers that take one ignore it.
/// </remarks>
[Flags]
public enum GradeAxes
{
    None = 0,

    /// <summary>The signal axis, the detected stars deviation.</summary>
    Stars = 1,

    /// <summary>The sharpness axis, the HFR deviation.</summary>
    Hfr = 2,

    /// <summary>The roundness axis, the eccentricity deviation.</summary>
    Eccentricity = 4,

    /// <summary>Every axis, which is the score spec 12.4 defines.</summary>
    All = Stars | Hfr | Eccentricity,
}

/// <summary>The one text form of a <see cref="GradeAxes"/> selection, shared by the
/// <c>display.target_page.grade_axes</c> settings key and the <c>session_grade_axes.axes</c>
/// column, so a value written by one reads back through the other's parser.</summary>
public static class GradeAxesText
{
    private const string StarsToken = "stars";
    private const string HfrToken = "hfr";
    private const string EccentricityToken = "eccentricity";

    /// <summary>The selection a comma-separated list names. Tokens are trimmed and compared
    /// without case, and a token that names no axis is ignored. Null when the text names no axis
    /// at all, never <see cref="GradeAxes.None"/>, so a caller falls back to its own default.</summary>
    public static GradeAxes? Parse(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
        {
            return null;
        }

        var axes = GradeAxes.None;
        foreach (var token in stored.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Equals(StarsToken, StringComparison.OrdinalIgnoreCase))
            {
                axes |= GradeAxes.Stars;
            }
            else if (token.Equals(HfrToken, StringComparison.OrdinalIgnoreCase))
            {
                axes |= GradeAxes.Hfr;
            }
            else if (token.Equals(EccentricityToken, StringComparison.OrdinalIgnoreCase))
            {
                axes |= GradeAxes.Eccentricity;
            }
        }

        return axes == GradeAxes.None ? null : axes;
    }

    /// <summary>The stored form: the selected axes' tokens in the fixed order stars, hfr,
    /// eccentricity, comma separated. Bits outside <see cref="GradeAxes.All"/> are dropped, and an
    /// empty selection is the empty string, which <see cref="Parse"/> reads as null.</summary>
    public static string ToStored(GradeAxes axes)
    {
        List<string> tokens = [];
        if (axes.HasFlag(GradeAxes.Stars))
        {
            tokens.Add(StarsToken);
        }

        if (axes.HasFlag(GradeAxes.Hfr))
        {
            tokens.Add(HfrToken);
        }

        if (axes.HasFlag(GradeAxes.Eccentricity))
        {
            tokens.Add(EccentricityToken);
        }

        return string.Join(",", tokens);
    }
}
