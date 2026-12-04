using GalactiLog.App.Views.TargetDetail.Parts;

namespace GalactiLog.App.Views.TargetDetail.Layouts;

/// <summary>The width rule of the region that holds the frames table, shared by every layout that
/// places one. The chrome above the column header is one line from <see cref="WideWidth"/> and the
/// compact two under it; on the one line the outlier pills leave their button for a row of their
/// own from <see cref="PillsWidth"/> and the table's actions take their labels from
/// <see cref="LabelsWidth"/>. Each figure is what a single-rig night with all five outlier pills
/// needs on one line at the default text size, with room for the next size up; a night that needs
/// more wraps its Filter segment onto a second line.</summary>
public static class FramesColumn
{
    public const double WideWidth = 1090d;

    public const double PillsWidth = 1420d;

    public const double LabelsWidth = 1670d;

    public static void Apply(FramesPart frames, double width)
    {
        frames.IsCompact = width < WideWidth;
        frames.HasPillRow = width >= PillsWidth;
        frames.HasActionLabels = width >= LabelsWidth;
    }
}
