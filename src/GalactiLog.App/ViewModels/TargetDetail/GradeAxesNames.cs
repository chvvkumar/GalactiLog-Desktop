using GalactiLog.Core.Metrics;

namespace GalactiLog.App.ViewModels.TargetDetail;

/// <summary>How a selection of grade axes is written for a reader, in the fixed order star
/// count, HFR, eccentricity. One place, so the toolbar button, its tip and the Settings card name
/// an axis the same way.</summary>
public static class GradeAxesNames
{
    /// <summary>The short form a toolbar button has room for: "Stars, HFR, Ecc".</summary>
    public static string Short(GradeAxes axes) => string.Join(", ", Names(axes, "Stars", "HFR", "Ecc"));

    /// <summary>The full form a tip reads: "star count, HFR and eccentricity".</summary>
    public static string Long(GradeAxes axes)
    {
        var names = Names(axes, "star count", "HFR", "eccentricity");
        return names.Count switch
        {
            0 => "",
            1 => names[0],
            _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
        };
    }

    private static List<string> Names(GradeAxes axes, string stars, string hfr, string eccentricity)
    {
        List<string> names = [];
        if (axes.HasFlag(GradeAxes.Stars))
        {
            names.Add(stars);
        }

        if (axes.HasFlag(GradeAxes.Hfr))
        {
            names.Add(hfr);
        }

        if (axes.HasFlag(GradeAxes.Eccentricity))
        {
            names.Add(eccentricity);
        }

        return names;
    }
}
