using System.Globalization;

namespace GalactiLog.Api.Services.Targets;

/// <summary>How a stored value is written into a <c>V1</c> record.</summary>
internal static class V1Values
{
    /// <summary>A measurement, or null when there is none or it is NaN or infinite: the
    /// serializer throws on those, and a number that is not a number is no measurement.</summary>
    public static double? Finite(double? value) => value is { } number && double.IsFinite(number) ? number : null;

    /// <summary>A total the web's model requires. A sum that is not finite answers 0.</summary>
    public static double FiniteOrZero(double value) => double.IsFinite(value) ? value : 0d;

    /// <summary>A night as the web writes one, <c>2026-03-01</c>.</summary>
    public static string Night(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string? Night(DateOnly? date) => date is { } value ? Night(value) : null;

    /// <summary>A capture time as the web's <c>isoformat()</c> writes one:
    /// <c>2026-03-01T03:12:45+00:00</c>, with six fractional digits only when there is a
    /// fraction. <c>capture_date</c> is stored in UTC.</summary>
    public static string? CaptureTime(DateTime? captured)
    {
        if (captured is not { } value)
        {
            return null;
        }

        var format = value.Ticks % TimeSpan.TicksPerSecond == 0
            ? "yyyy-MM-dd'T'HH:mm:ss"
            : "yyyy-MM-dd'T'HH:mm:ss.ffffff";
        return value.ToString(format, CultureInfo.InvariantCulture) + "+00:00";
    }
}
