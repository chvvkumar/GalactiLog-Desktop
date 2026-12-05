using System.Globalization;
using GalactiLog.Api.V1;
using GalactiLog.Core.Metrics;
using GalactiLog.Data.Queries;

namespace GalactiLog.Api.Services.Library;

// The desktop's mosaic read (MosaicDetail, spec 12.17) as the web's two public models. The two
// applications do not model a panel the same way, and the differences are settled here:
//
// A web panel belongs to one target. A desktop panel is a label whose nights may come from any
// target (ruling R19), so target_id and target_name name the panel's primary target: the one
// whose included nights carry the most integration, the first by name on a tie. A panel that
// counts no night yet falls back to the same rule over the nights it is offered, and a panel
// with no rows at all names no target: both fields are the empty string, never an invented id.
//
// A panel's position is the median pointing of the frames it counts, and the primary target's
// catalogued position where no counted frame carries coordinates (MosaicPointingQuery).
//
// filter_totals and available_filters are keyed by canonical filter name (spec 5.8.4), where the
// web keys them by the raw FILTER value.
internal static class MosaicProjection
{
    private const string DateFormat = "yyyy-MM-dd";

    public static V1MosaicSummary Summary(MosaicDetail mosaic) => new()
    {
        Id = mosaic.Id.ToString(),
        Name = mosaic.Name,
        Notes = mosaic.Notes,
        PanelCount = mosaic.Panels.Count,
        TotalIntegrationSeconds = Finite.OrZero(mosaic.IntegrationSeconds),
        TotalFrames = mosaic.Frames,
        CompletionPct = CompletionPct([.. mosaic.Panels.Select(panel => panel.IntegrationSeconds)]),
        FirstSession = Date(mosaic.FirstNight),
        LastSession = Date(mosaic.LastNight),
    };

    public static V1MosaicDetail Detail(MosaicDetail mosaic, MosaicPointing pointing) => new()
    {
        Id = mosaic.Id.ToString(),
        Name = mosaic.Name,
        Notes = mosaic.Notes,
        TotalIntegrationSeconds = Finite.OrZero(mosaic.IntegrationSeconds),
        TotalFrames = mosaic.Frames,
        AvailableFilters = AvailableFilters(mosaic),
        Panels = [.. mosaic.Panels.Select(panel => Panel(panel, pointing))],
    };

    /// <summary>The web's completion figure (<c>mosaic_stats.py</c>): each panel's integration as
    /// a share of the leading panel's, averaged, as a percentage to one decimal. Zero for a mosaic
    /// with no panels and for one whose panels have no integration yet.</summary>
    internal static double CompletionPct(IReadOnlyList<double> panelSeconds)
    {
        var leading = panelSeconds.Count == 0 ? 0 : panelSeconds.Max();
        if (!(leading > 0) || !double.IsFinite(leading))
        {
            return 0;
        }

        var share = panelSeconds.Sum(seconds => Math.Min(seconds / leading, 1.0)) / panelSeconds.Count * 100;
        return Finite.OrZero(PythonNumerics.RoundLikePython(share, 1));
    }

    /// <summary>The panel's primary target, or null for a panel with no rows.</summary>
    internal static (Guid Id, string Name)? PrimaryTarget(PanelDetail panel)
        => Leading(panel.Included) ?? Leading(panel.Available);

    private static (Guid Id, string Name)? Leading(IReadOnlyList<PanelNight> nights)
        => nights
            .GroupBy(night => night.TargetId)
            .Select(group => (Id: group.Key, group.First().TargetName, Seconds: group.Sum(night => night.IntegrationSeconds)))
            .OrderByDescending(target => target.Seconds)
            .ThenBy(target => target.TargetName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(target => target.Id)
            .Select(target => ((Guid Id, string Name)?)(target.Id, target.TargetName))
            .FirstOrDefault();

    private static V1MosaicPanel Panel(PanelDetail panel, MosaicPointing pointing)
    {
        var primary = PrimaryTarget(panel);
        var catalogued = primary is { } target ? pointing.Targets.GetValueOrDefault(target.Id) : null;
        var measured = pointing.Panels.GetValueOrDefault(panel.Id);

        return new V1MosaicPanel
        {
            PanelId = panel.Id.ToString(),
            TargetId = primary?.Id.ToString() ?? "",
            TargetName = primary?.Name ?? "",
            PanelLabel = panel.Label,
            SortOrder = panel.SortOrder,
            Position = new V1Position
            {
                Ra = Finite.OrNull(measured?.RaDeg ?? catalogued?.RaDeg),
                Dec = Finite.OrNull(measured?.DecDeg ?? catalogued?.DecDeg),
            },
            TotalIntegrationSeconds = Finite.OrZero(panel.IntegrationSeconds),
            TotalFrames = panel.Frames,
            FilterTotals = ByIntegration(panel.IntegrationByFilter),

            // The newest night that put a frame in the panel. An included night whose frames have
            // since left the library counts nothing and is not the last session.
            LastSessionDate = Date(panel.Included.Where(night => night.Frames > 0).Max(night => (DateOnly?)night.Date)),
        };
    }

    // The web's order: most integration first (find_default_filter). The name breaks a tie so the
    // list does not reorder between reads.
    private static IReadOnlyList<string> AvailableFilters(MosaicDetail mosaic)
        => [.. mosaic.Panels
            .SelectMany(panel => panel.IntegrationByFilter)
            .GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Filter: group.Key, Seconds: group.Sum(pair => pair.Value)))
            .OrderByDescending(filter => filter.Seconds)
            .ThenBy(filter => filter.Filter, StringComparer.OrdinalIgnoreCase)
            .Select(filter => filter.Filter)];

    private static Dictionary<string, double> ByIntegration(IReadOnlyDictionary<string, double> seconds)
    {
        var ordered = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in seconds.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            ordered[pair.Key] = Finite.OrZero(pair.Value);
        }

        return ordered;
    }

    private static string? Date(DateOnly? date)
        => date?.ToString(DateFormat, CultureInfo.InvariantCulture);
}
