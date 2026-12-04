using Avalonia.Controls;
using GalactiLog.App.Controls.Table;
using GalactiLog.App.Views.TargetDetail.Parts;
using GalactiLog.Core.Settings;

namespace GalactiLog.App.Views.TargetDetail.Layouts;

/// <summary>The width rule of the sidebar column that holds the Nights list. Collapsed, the column
/// is the rail (the stop). Open, the list keeps its own width and the column shows its left part,
/// from the narrowest open form (the fixed columns under the whole title line) to the table's own
/// width (open); the night pane covers the rest (spec.md, Nights list). No width between the stop
/// and the narrowest open form is drawn: a gesture there is the rail when it is nearer the stop
/// and the narrowest open form otherwise.</summary>
public static class LedgerColumn
{
    /// <summary>The column's width from what is stored: collapsed is the stop, nothing stored is
    /// fully open, and an open width is held between the narrowest open form and open, so a width
    /// stored under another type size or by an older form still opens the list.</summary>
    public static double WidthOf(double? width, bool collapsed, double stop, double narrow, double open)
        => collapsed ? stop : Math.Clamp(width ?? open, narrow, Math.Max(narrow, open));

    /// <summary>Whether a gesture's width is the rail: under the narrowest open form and nearer
    /// the stop than it.</summary>
    public static bool IsNearerTheStop(double width, double stop, double narrow) => width < (stop + narrow) / 2d;

    /// <summary>A released width: nearer the stop it stores collapsed and keeps the last open width
    /// for the chevron; at open it stores fully open (null), which follows the open width when a
    /// custom column is added later.</summary>
    public static TargetLayoutState Committed(TargetLayoutState state, double width, double stop, double narrow, double open)
    {
        if (IsNearerTheStop(width, stop, narrow))
        {
            return state with { SidebarCollapsed = true };
        }

        var drawn = Math.Max(width, narrow);
        return drawn >= open - 0.5
            ? state with { SidebarWidth = null, SidebarCollapsed = false }
            : state with { SidebarWidth = drawn, SidebarCollapsed = false };
    }

    /// <summary>A key step from <paramref name="current"/>: inside the open travel it is the step
    /// itself and ends on the narrowest open form, and the undrawn widths under that form are one
    /// step, down to the stop or up from it.</summary>
    public static double Stepped(double current, double step, double stop, double narrow)
        => current + step >= narrow - 0.5 ? current + step
            : step > 0 || current > narrow + 0.5 ? narrow
            : stop;

    // The list's vertical bar is always drawn at the column's right edge, so every edge carries it.
    public static double StopOf(NightsLedgerPart ledger) => ledger.CollapsedWidth + TableMetrics.ScrollBarSize;

    public static double NarrowOf(NightsLedgerPart ledger)
        => Math.Max(StopOf(ledger), ledger.NarrowWidth + TableMetrics.ScrollBarSize);

    /// <summary>Open, capped at <paramref name="room"/> (ruling R7): extra custom columns stay
    /// covered rather than squeezing the night pane. The narrowest open form is never capped, so
    /// the title line and the fixed columns are drawn whole whenever the list is open.</summary>
    public static double OpenOf(NightsLedgerPart ledger, double room)
        => Math.Max(NarrowOf(ledger), Math.Min(ledger.OpenWidth + TableMetrics.ScrollBarSize, room));

    public static void Apply(Control column, NightsLedgerPart ledger, double? width, bool collapsed, double room)
    {
        // Unmeasured: the column takes the part's own width, the rail's or the open list's, and the
        // open form's first layout pass reports the extents, which applies again.
        if (ledger.OpenWidth <= 0d)
        {
            column.Width = double.NaN;
            ledger.IsCollapsed = collapsed;
            return;
        }

        column.Width = WidthOf(width, collapsed, StopOf(ledger), NarrowOf(ledger), OpenOf(ledger, room));
        ledger.IsCollapsed = collapsed;
    }
}
