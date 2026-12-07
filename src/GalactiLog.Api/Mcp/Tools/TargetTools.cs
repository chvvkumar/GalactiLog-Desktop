using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using GalactiLog.Api.Services;
using GalactiLog.Api.V1;
using ModelContextProtocol.Server;

namespace GalactiLog.Api.Mcp.Tools;

// Everything addressed by a target. A model starts at search_targets or list_targets, which give
// the id every other tool here takes.
[McpServerToolType]
public static class TargetReadTools
{
    private const string TargetIdText =
        "The target's id: a UUID from search_targets or list_targets, not the target's name.";

    private const string FromDateText =
        "The first night to include, written YYYY-MM-DD, inclusive. Nights are the imaging nights " +
        "the other tools report (a night spans midnight), not calendar dates of capture times. " +
        "Omit for no lower bound.";

    private const string ToDateText =
        "The last night to include, written YYYY-MM-DD, inclusive. Omit for no upper bound. Must " +
        "not be before from_date.";

    [McpServerTool(Name = "search_targets", Title = "Search targets", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Finds targets in the user's imaging log by name, best match first. Matches the primary " +
        "name, catalogue designations and common names (\"M 31\", \"NGC 7000\", \"Andromeda\"). " +
        "Each hit carries the target's id, which the other target tools take. Only targets the " +
        "user has imaged are found; this is not a sky catalogue.")]
    public static async Task<McpSearchResult> SearchTargets(
        ITargetsApi targets,
        [Description("The name or part of a name to look for.")] string query,
        [Description("The most hits to return, 1 to 25.")] [Range(1, McpLimits.MaxSearchLimit)] int limit = McpLimits.DefaultSearchLimit,
        CancellationToken ct = default)
    {
        var q = query?.Trim();
        if (string.IsNullOrEmpty(q))
        {
            throw ApiException.Validation("query must not be empty");
        }

        var most = McpArgs.PageSize(limit, McpLimits.MaxSearchLimit, "limit");
        var hits = await targets.SearchAsync(q, most, ct);
        return new McpSearchResult { Items = hits, MoreMayExist = hits.Count >= most };
    }

    [McpServerTool(Name = "list_targets", Title = "List targets", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists the targets the user has imaged, one page at a time, each with its id, names, " +
        "position (RA and Dec in degrees, J2000), object type, total integration in seconds, frame " +
        "count, seconds per filter, equipment, and first and last night. The answer's total counts " +
        "every target and next_page is the page to ask for next, or null on the last page. " +
        "With from_date or to_date the list covers only that window of nights: every total " +
        "(integration, frame count, seconds per filter, equipment, first and last night) counts " +
        "only the target's frames from those nights, a target with no frame in the window is " +
        "left out, and total counts the targets left.")]
    public static async Task<McpPage<V1TargetSummary>> ListTargets(
        ITargetsApi targets,
        [Description("The page to return, from 1.")] [Range(1, int.MaxValue)] int page = 1,
        [Description("Targets per page, 1 to 50.")] [Range(1, McpLimits.MaxTargetPageSize)] int page_size = McpLimits.DefaultTargetPageSize,
        [Description(
            "The order: integration (total integration time), last_session (most recent night), " +
            "name, or equipment.")]
        [AllowedValues("integration", "last_session", "name", "equipment")] string sort_by = "integration",
        [Description(
            "True for descending, false for ascending. Omit for the usual order: name and " +
            "equipment A to Z, the others largest or most recent first.")] bool? descending = null,
        [Description(FromDateText)] string? from_date = null,
        [Description(ToDateText)] string? to_date = null,
        CancellationToken ct = default)
    {
        var nights = McpArgs.Nights(from_date, to_date);
        var sort = sort_by switch
        {
            "integration" => TargetSort.Integration,
            "last_session" => TargetSort.LastSession,
            "name" => TargetSort.Name,
            "equipment" => TargetSort.Equipment,
            _ => throw ApiException.Validation("sort_by must be one of: integration, last_session, name, equipment"),
        };
        var query = new TargetListQuery(
            McpArgs.Page(page),
            McpArgs.PageSize(page_size, McpLimits.MaxTargetPageSize),
            sort,
            descending ?? sort is not (TargetSort.Name or TargetSort.Equipment),
            nights);

        var result = await targets.ListAsync(query, ct);
        return new McpPage<V1TargetSummary>
        {
            Items = result.Items,
            Page = result.Page,
            PageSize = result.PageSize,
            Total = result.Total,
            NextPage = McpPaging.Next(result.Page, result.PageSize, result.Total),
        };
    }

    [McpServerTool(Name = "get_target", Title = "Target details", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Returns everything the log holds about one target: names, position (degrees, J2000), " +
        "constellation, magnitude, size, totals (integration in seconds, frames, nights, seconds " +
        "per filter), average quality over all its frames (HFR in pixels, FWHM and guiding RMS " +
        "in arcseconds, eccentricity, star count), the catalogue's description and the user's own " +
        "notes. The totals mix every rig; rig_totals splits them by telescope, camera and filter " +
        "(integration in seconds and frame count for each combination, null where a frame " +
        "records no name), and its entries sum to the totals. " +
        "It also gives the usable integration by the application's own frame grade (the " +
        "grade_band list_frames shows): usable_integration_seconds and usable_frames in total, and " +
        "usable_filter_totals (seconds) and usable_filter_frames per filter, keyed as filter_totals " +
        "is. A frame is usable unless its grade is reject; a frame the application could not grade " +
        "counts as usable. total_integration_seconds, total_frames and filter_totals stay the raw " +
        "figures over every frame.")]
    public static Task<V1TargetDetail> GetTarget(
        ITargetsApi targets,
        [Description(TargetIdText)] string target_id,
        CancellationToken ct = default)
        => targets.GetAsync(McpArgs.TargetId(target_id), ct);

    [McpServerTool(Name = "list_sessions", Title = "List a target's sessions", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists the nights one target was imaged on: for each its date (YYYY-MM-DD), frame count, " +
        "integration in seconds, filters and equipment. Pass a date on to get_session for that " +
        "night's detail. The answer's total counts every night and next_page is the page to ask " +
        "for next, or null on the last page.")]
    public static async Task<McpPage<V1SessionSummary>> ListSessions(
        ITargetsApi targets,
        [Description(TargetIdText)] string target_id,
        [Description("The page to return, from 1.")] [Range(1, int.MaxValue)] int page = 1,
        [Description("Nights per page, 1 to 200.")] [Range(1, McpLimits.MaxRowPageSize)] int page_size = McpLimits.DefaultRowPageSize,
        CancellationToken ct = default)
    {
        var id = McpArgs.TargetId(target_id);
        var number = McpArgs.Page(page);
        var size = McpArgs.PageSize(page_size, McpLimits.MaxRowPageSize);
        return McpPage<V1SessionSummary>.Slice(await targets.ListSessionsAsync(id, ct), number, size);
    }

    [McpServerTool(Name = "get_session", Title = "Session details", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Returns one night of one target: frames and integration (seconds) in total and per " +
        "filter, equipment, gain, offset, sensor temperature (°C), first and last frame time, the " +
        "night's medians (HFR in pixels, FWHM and guiding RMS in arcseconds, eccentricity, star " +
        "count, airmass, ambient temperature in °C, humidity and cloud cover in percent) and the " +
        "user's notes for the night.")]
    public static Task<V1SessionDetail> GetSession(
        ITargetsApi targets,
        [Description(TargetIdText)] string target_id,
        [Description("The night, written YYYY-MM-DD, as list_sessions and list_nights give it.")] string session_date,
        CancellationToken ct = default)
        => targets.GetSessionAsync(McpArgs.TargetId(target_id), McpArgs.Night(session_date, "session_date"), ct);

    [McpServerTool(Name = "list_frames", Title = "List a target's frames", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists one target's light frames in capture order, oldest first, over all its nights, " +
        "one page at a time. Each frame has its capture time, night (session_date), filter, " +
        "exposure in seconds, equipment and measurements: HFR in pixels, FWHM and guiding RMS in " +
        "arcseconds, eccentricity, star count, ADU statistics, gain, temperatures in °C, " +
        "altitude in degrees and airmass. Each frame also carries the grade the application's " +
        "frame table shows the user: grade_score, 0 to 100 with higher better, and grade_band, " +
        "one of better, neutral, watch or reject. Both are null when the frame could not be " +
        "graded (its night has too few comparable frames, or it lacks the measurements). Use this " +
        "grade rather than your own HFR, star count or RMS cut-offs. " +
        "Frames are large; prefer get_session or get_target " +
        "when a night's or a target's medians answer the question. Pass telescope or camera to " +
        "keep one rig's frames only; a frame's own telescope and camera are the names its file " +
        "recorded, which may be an alias of the name passed. With from_date or to_date only " +
        "frames from that window of nights are listed. The answer's total counts every frame " +
        "kept and next_page is the page to ask for next, or null on the last page. " +
        "Each frame also carries its pointing, which tells framings of one target apart: ra_deg " +
        "(0 to 360) and dec_deg (-90 to 90) are the mount's coordinates in degrees as the " +
        "capture software wrote them in the FITS header (RA and DEC, else OBJCTRA and OBJCTDEC), " +
        "stored as written, not precessed (N.I.N.A. writes J2000); they are not a plate solve of " +
        "the image, so expect the mount's pointing error. rotator_position is the rotator's " +
        "mechanical angle in degrees, not the sky position angle, and is null without a " +
        "rotator. pier_side is the side of the pier the mount was on, as N.I.N.A.'s image metadata " +
        "recorded it (text as written, for example East or West), or null.")]
    public static async Task<McpPage<V1Frame>> ListFrames(
        ITargetsApi targets,
        [Description(TargetIdText)] string target_id,
        [Description("The page to return, from 1.")] [Range(1, int.MaxValue)] int page = 1,
        [Description("Frames per page, 1 to 100.")] [Range(1, McpLimits.MaxFramePageSize)] int page_size = McpLimits.DefaultFramePageSize,
        [Description(
            "Only frames taken with this telescope: its name as get_target's rig_totals and " +
            "equipment give it, matched exactly but ignoring case (an alias the user set up " +
            "counts as its name). Omit for every telescope.")] string? telescope = null,
        [Description(
            "Only frames taken with this camera: its name as get_target's rig_totals and " +
            "equipment give it, matched exactly but ignoring case (an alias the user set up " +
            "counts as its name). Omit for every camera.")] string? camera = null,
        [Description(FromDateText)] string? from_date = null,
        [Description(ToDateText)] string? to_date = null,
        CancellationToken ct = default)
    {
        var id = McpArgs.TargetId(target_id);
        var number = McpArgs.Page(page);
        var size = McpArgs.PageSize(page_size, McpLimits.MaxFramePageSize);
        var nights = McpArgs.Nights(from_date, to_date);

        // Without a rig the call is the one the REST route makes.
        var result = string.IsNullOrWhiteSpace(telescope) && string.IsNullOrWhiteSpace(camera)
            ? await targets.ListFramesAsync(id, number, size, nights, ct)
            : await targets.ListFramesAsync(id, number, size, nights, new FrameRigFilter(telescope, camera), ct);
        return new McpPage<V1Frame>
        {
            Items = result.Items,
            Page = result.Page,
            PageSize = result.PageSize,
            Total = result.Total,
            NextPage = McpPaging.Next(result.Page, result.PageSize, result.Total),
        };
    }

    [McpServerTool(Name = "get_acquisition_export", Title = "Acquisition summary", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Returns one target's acquisition summary, as used for an AstroBin upload: one row per " +
        "night, filter and exposure length (frames, exposure and total seconds, gain, sensor " +
        "temperature, FWHM, sky quality), with the equipment, the nights covered, calibration " +
        "frame counts, total integration in seconds and the site's Bortle class. The rows are " +
        "paged: rows_total counts them all and rows_next_page is the page to ask for next, or " +
        "null. Every other field describes the whole selection on every page.")]
    public static async Task<McpExport> GetAcquisitionExport(
        ITargetsApi targets,
        [Description(TargetIdText)] string target_id,
        [Description(
            "The nights to include, each written YYYY-MM-DD. Omit for every night. A night the " +
            "target has no frames on adds nothing.")] string[]? session_dates = null,
        [Description("The page of rows to return, from 1.")] [Range(1, int.MaxValue)] int page = 1,
        [Description("Rows per page, 1 to 200.")] [Range(1, McpLimits.MaxExportPageSize)] int page_size = McpLimits.DefaultExportPageSize,
        CancellationToken ct = default)
    {
        var id = McpArgs.TargetId(target_id);
        var number = McpArgs.Page(page);
        var size = McpArgs.PageSize(page_size, McpLimits.MaxExportPageSize);

        // An empty list means what leaving it out means. Passed down as an empty selection it
        // would select no night at all, which nobody asks for.
        IReadOnlyList<DateOnly>? nights = session_dates is { Length: > 0 }
            ? [.. session_dates.Select(date => McpArgs.Night(date, "session_dates entries")).Distinct()]
            : null;

        return McpExport.From(await targets.ExportAsync(id, nights, ct), number, size);
    }
}
