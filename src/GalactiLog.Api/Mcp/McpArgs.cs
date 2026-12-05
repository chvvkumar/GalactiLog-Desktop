using GalactiLog.Api.Endpoints;
using GalactiLog.Api.Services;

namespace GalactiLog.Api.Mcp;

/// <summary>
/// The page sizes of the MCP tools. They sit well under the REST routes' limits
/// (<see cref="ApiLimits"/>) because a tool result is not read by a program that can stream it:
/// it lands whole in a model's context, where a thousand frames would crowd out the question.
/// </summary>
public static class McpLimits
{
    public const int DefaultSearchLimit = 10;
    public const int MaxSearchLimit = 25;

    /// <summary>A target summary is about half a kilobyte of JSON.</summary>
    public const int DefaultTargetPageSize = 25;
    public const int MaxTargetPageSize = 50;

    /// <summary>A frame is about thirty fields, the largest row any tool returns.</summary>
    public const int DefaultFramePageSize = 50;
    public const int MaxFramePageSize = 100;

    /// <summary>Nights, a target's sessions and mosaics: a handful of fields each.</summary>
    public const int DefaultRowPageSize = 50;
    public const int MaxRowPageSize = 200;

    /// <summary>The rows of an acquisition export, one per night, filter and exposure.</summary>
    public const int DefaultExportPageSize = 100;
    public const int MaxExportPageSize = 200;
}

/// <summary>
/// What a tool checks in its arguments before it calls a service, as <see cref="V1Params"/> does
/// for a route. The refusals are worded for a model: each says what the value has to be and, for
/// an id, which tool gives one, because the commonest mistake is a name where an id belongs.
/// </summary>
internal static class McpArgs
{
    public static Guid TargetId(string? raw)
        => Guid.TryParse(raw, out var id)
            ? id
            : throw ApiException.Validation(
                "target_id must be a UUID, not a name. Call search_targets with the target's name to get its id.");

    public static Guid MosaicId(string? raw)
        => Guid.TryParse(raw, out var id)
            ? id
            : throw ApiException.Validation("mosaic_id must be a UUID, not a name. Call list_mosaics to get it.");

    /// <summary>A night, written YYYY-MM-DD.</summary>
    public static DateOnly Night(string? raw, string name)
        => V1Params.TryDate(raw, out var date)
            ? date
            : throw ApiException.BadRequest($"{name} must be a night written YYYY-MM-DD, for example 2026-03-14");

    /// <summary>The from_date / to_date window, each end optional and inclusive; null or empty is
    /// no bound, as list_nights reads it. Crossed ends are refused: they would select nothing,
    /// which a model would read as an empty log.</summary>
    public static NightRange Nights(string? fromDate, string? toDate)
    {
        DateOnly? from = string.IsNullOrEmpty(fromDate) ? null : Night(fromDate, "from_date");
        DateOnly? to = string.IsNullOrEmpty(toDate) ? null : Night(toDate, "to_date");
        return from > to
            ? throw ApiException.Validation(
                $"from_date ({fromDate}) must be on or before to_date ({toDate}); both nights are inclusive")
            : new NightRange(from, to);
    }

    public static int Page(int page)
        => page >= 1 ? page : throw ApiException.Validation("page must be greater than or equal to 1");

    /// <summary>A page size inside its limits. Too large a value is refused rather than quietly
    /// lowered, so a model never reads a short page as the whole list.</summary>
    public static int PageSize(int value, int max, string name = "page_size")
    {
        if (value < 1)
        {
            throw ApiException.Validation($"{name} must be greater than or equal to 1");
        }

        return value <= max
            ? value
            : throw ApiException.Validation(
                $"{name} must be less than or equal to {max}. Ask for the rest with the next page instead.");
    }
}
