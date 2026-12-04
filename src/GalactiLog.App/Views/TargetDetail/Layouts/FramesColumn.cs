using GalactiLog.App.Views.TargetDetail.Parts;

namespace GalactiLog.App.Views.TargetDetail.Layouts;

/// <summary>The width rule of the region that holds the frames table, shared by every layout that
/// places one. The chrome above the column header is one line from <see cref="WideWidth"/> and the
/// compact two under it; on the one line the outlier pills leave their button for a row of their
/// own from <see cref="PillsWidth"/>, the table's actions and Grade by take their labels from
/// <see cref="LabelsWidth"/>, and Grade by names the axes in use after its label from
/// <see cref="GradeNamesWidth"/>. Each figure is what a single-rig night with all five outlier
/// pills needs on one line at the default text size, with Grade by at its widest for the form: a
/// glyph under <see cref="LabelsWidth"/>, its two words from there, and its longest pair of axes
/// from <see cref="GradeNamesWidth"/>. A night that needs more wraps its Filter segment onto a
/// second line.</summary>
public static class FramesColumn
{
    public const double WideWidth = 1140d;

    public const double PillsWidth = 1470d;

    public const double LabelsWidth = 1805d;

    public const double GradeNamesWidth = 1925d;

    public static void Apply(FramesPart frames, double width)
    {
        frames.IsCompact = width < WideWidth;
        frames.HasPillRow = width >= PillsWidth;
        frames.HasActionLabels = width >= LabelsWidth;
        frames.HasGradeAxesNames = width >= GradeNamesWidth;
    }
}
