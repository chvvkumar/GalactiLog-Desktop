namespace GalactiLog.Core.Settings;

/// <summary>The one text form of a <see cref="GradingBaseline"/>, the
/// <c>display.target_page.grading_baseline</c> key, shared by the Target detail page and the local
/// API so the two read a stored value the same way.</summary>
public static class GradingBaselineText
{
    /// <summary>Spec 5.8.2's "a stored value outside a key's listed set reads as that key's
    /// default rather than throwing". Only <c>rig</c>, ordinal and case insensitive, is
    /// <see cref="GradingBaseline.Rig"/>; everything else, junk included, is the default.</summary>
    public static GradingBaseline Parse(string? stored)
        => string.Equals(stored, "rig", StringComparison.OrdinalIgnoreCase)
            ? GradingBaseline.Rig
            : GradingBaseline.Session;

    /// <summary>The stored form of <paramref name="baseline"/>, the lower-case literal spec
    /// 5.8.2's table lists.</summary>
    public static string ToStored(GradingBaseline baseline)
        => baseline == GradingBaseline.Rig ? "rig" : "session";
}
