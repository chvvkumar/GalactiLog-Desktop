using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using GalactiLog.Api.Services;
using GalactiLog.Api.V1;
using ModelContextProtocol.Server;

namespace GalactiLog.Api.Mcp.Tools;

// What is not addressed by a target: the nights, the library's totals, guiding and mosaics.
[McpServerToolType]
public static class LibraryReadTools
{
    [McpServerTool(Name = "list_nights", Title = "List imaging nights", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists the nights the user imaged on, over all targets: for each its date (YYYY-MM-DD), " +
        "integration in seconds, number of targets and number of light frames. Narrow it with " +
        "year or with from_date and to_date. matched_integration_seconds and matched_frames sum " +
        "every night that matched, not only this page; total counts those nights and next_page " +
        "is the page to ask for next, or null on the last page. With include_rigs, " +
        "rigs_by_night says what each rig captured on each night of the page.")]
    public static async Task<McpNightPage> ListNights(
        ILibraryApi library,
        [Description("Only this calendar year's nights, for example 2026. Omit for every year.")] int? year = null,
        [Description("Only nights on or after this date, written YYYY-MM-DD.")] string? from_date = null,
        [Description("Only nights on or before this date, written YYYY-MM-DD.")] string? to_date = null,
        [Description("True for the most recent night first, false for the oldest first.")] bool newest_first = true,
        [Description("The page to return, from 1.")] [Range(1, int.MaxValue)] int page = 1,
        [Description("Nights per page, 1 to 200.")] [Range(1, McpLimits.MaxRowPageSize)] int page_size = McpLimits.DefaultRowPageSize,
        [Description(
            "True to add rigs_by_night: for each night on this page, keyed by its date, the rigs " +
            "used (telescope and camera), each with its integration in seconds, its light frame " +
            "count and the targets it captured, each with target_id, name, seconds and frames. " +
            "A night's rigs sum to its integration and frames. target_id is null for frames " +
            "whose object name matched no target. Omit or false to leave rigs_by_night null.")]
        bool include_rigs = false,
        CancellationToken ct = default)
    {
        var number = McpArgs.Page(page);
        var size = McpArgs.PageSize(page_size, McpLimits.MaxRowPageSize);

        DateOnly? from = string.IsNullOrEmpty(from_date) ? null : McpArgs.Night(from_date, "from_date");
        DateOnly? to = string.IsNullOrEmpty(to_date) ? null : McpArgs.Night(to_date, "to_date");

        // The REST reading of "no year" is the last 365 days, which is not what "omit for every
        // year" promises a model. Without a year the range is asked for outright; with one, the
        // year is read and the dates narrow it. A night's date is YYYY-MM-DD text, which orders
        // as the dates do, so the bounds are compared as text.
        var nights = year is null
            ? await library.ListNightsBetweenAsync(from, to, ct)
            : await library.ListNightsAsync(year, ct);
        var fromText = from?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var toText = to?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var matched = nights
            .Where(night => (fromText is null || string.CompareOrdinal(night.Date, fromText) >= 0)
                && (toText is null || string.CompareOrdinal(night.Date, toText) <= 0))
            .OrderBy(night => night.Date, StringComparer.Ordinal)
            .ToList();
        if (newest_first)
        {
            matched.Reverse();
        }

        var slice = McpPage<V1Night>.Slice(matched, number, size);

        // Only the page's nights: the split is for reading night by night, and the matched sums
        // already answer for the whole range.
        var rigs = include_rigs
            ? await library.ListNightRigsAsync(
                [.. slice.Items.Select(night => DateOnly.ParseExact(night.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture))], ct)
            : null;
        return new McpNightPage
        {
            Items = slice.Items,
            Page = slice.Page,
            PageSize = slice.PageSize,
            Total = slice.Total,
            NextPage = slice.NextPage,
            MatchedIntegrationSeconds = matched.Sum(night => night.IntegrationSeconds),
            MatchedFrames = matched.Sum(night => night.Frames),
            RigsByNight = rigs,
        };
    }

    [McpServerTool(Name = "get_library_stats", Title = "Library statistics", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Returns the overview of the whole imaging log: totals (targets, light frames, " +
        "integration in seconds, nights), the targets with the most integration, seconds per " +
        "filter, frames and seconds per camera and per telescope, and the observing site " +
        "(latitude and longitude in degrees, Bortle class) when the user has set one.")]
    public static Task<V1StatsOverview> GetLibraryStats(ILibraryApi library, CancellationToken ct = default)
        => library.GetStatsAsync(ct);

    [McpServerTool(Name = "get_guiding_stats", Title = "Guiding statistics", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Returns guiding performance from the user's guide logs: per telescope, the number of " +
        "guided sessions and hours, RMS error in arcseconds (total, RA, Dec), the RA to Dec " +
        "ratio, median settle time in seconds and the guide exposures used in milliseconds; and " +
        "the same RMS figures per telescope and altitude band. Empty lists mean no guide logs " +
        "have been imported.")]
    public static Task<V1Guiding> GetGuidingStats(ILibraryApi library, CancellationToken ct = default)
        => library.GetGuidingAsync(ct);

    [McpServerTool(Name = "list_mosaics", Title = "List mosaics", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists the user's mosaic projects: for each its id, name, notes, number of panels, " +
        "total integration in seconds, frame count, completion in percent and first and last " +
        "night. Pass an id on to get_mosaic for the panels. next_page is the page to ask for " +
        "next, or null on the last page.")]
    public static async Task<McpPage<V1MosaicSummary>> ListMosaics(
        ILibraryApi library,
        [Description("The page to return, from 1.")] [Range(1, int.MaxValue)] int page = 1,
        [Description("Mosaics per page, 1 to 200.")] [Range(1, McpLimits.MaxRowPageSize)] int page_size = McpLimits.DefaultRowPageSize,
        CancellationToken ct = default)
    {
        var number = McpArgs.Page(page);
        var size = McpArgs.PageSize(page_size, McpLimits.MaxRowPageSize);
        return McpPage<V1MosaicSummary>.Slice(await library.ListMosaicsAsync(ct), number, size);
    }

    [McpServerTool(Name = "get_mosaic", Title = "Mosaic details", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Returns one mosaic with its panels: for each panel its label, the target it is imaged " +
        "as (target_id works with the target tools), position (degrees, J2000), integration in " +
        "seconds in total and per filter, frame count and last night.")]
    public static Task<V1MosaicDetail> GetMosaic(
        ILibraryApi library,
        [Description("The mosaic's id: a UUID from list_mosaics, not its name.")] string mosaic_id,
        CancellationToken ct = default)
        => library.GetMosaicAsync(McpArgs.MosaicId(mosaic_id), ct);
}
