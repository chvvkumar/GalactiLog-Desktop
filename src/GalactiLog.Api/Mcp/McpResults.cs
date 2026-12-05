using GalactiLog.Api.V1;

namespace GalactiLog.Api.Mcp;

// What the tools return where a V1 record alone would not do. A REST route that lists answers a
// bare array, or a page without a way on; a model needs to be told there is more and how to ask
// for it. Each record here wraps V1 records untouched and names its own fields the way the V1
// pages do (items, page, page_size, total), so nothing a client knows from the REST API reads
// differently here.

/// <summary>One page of a list, with the page to ask for next.</summary>
public record McpPage<T>
{
    public required IReadOnlyList<T> Items { get; init; }
    public required int Page { get; init; }
    public required int PageSize { get; init; }

    /// <summary>How many entries the whole list has, not this page.</summary>
    public required int Total { get; init; }

    /// <summary>The page that follows this one, or null when this is the last.</summary>
    public int? NextPage { get; init; }

    /// <summary>Cuts one page out of a list a service returned whole.</summary>
    public static McpPage<T> Slice(IReadOnlyList<T> all, int page, int pageSize)
    {
        var skip = (long)(page - 1) * pageSize;
        return new McpPage<T>
        {
            Items = skip >= all.Count ? [] : [.. all.Skip((int)skip).Take(pageSize)],
            Page = page,
            PageSize = pageSize,
            Total = all.Count,
            NextPage = McpPaging.Next(page, pageSize, all.Count),
        };
    }
}

internal static class McpPaging
{
    public static int? Next(int page, int pageSize, int total)
        => (long)page * pageSize < total ? page + 1 : null;
}

/// <summary>A page of nights with the sums over every night that matched, so a question such as
/// "how many hours in 2025" is answered by the first page.</summary>
public sealed record McpNightPage : McpPage<V1Night>
{
    public required double MatchedIntegrationSeconds { get; init; }
    public required int MatchedFrames { get; init; }

    /// <summary>What each rig captured on each night of this page, keyed by the night's date;
    /// null unless the call asked for it with <c>include_rigs</c>.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<V1NightRig>>? RigsByNight { get; init; }
}

public sealed record McpSearchResult
{
    public required IReadOnlyList<V1SearchHit> Items { get; init; }

    /// <summary>True when the search returned as many hits as it was allowed, so there may be
    /// more behind them.</summary>
    public required bool MoreMayExist { get; init; }
}

/// <summary><see cref="V1Export"/> with its rows paged. Every other field is the export's own
/// and describes the whole selection, not the page.</summary>
public sealed record McpExport
{
    public required string TargetName { get; init; }
    public string? CatalogId { get; init; }
    public IReadOnlyList<V1ExportEquipment> Equipment { get; init; } = [];
    public IReadOnlyList<string> Dates { get; init; } = [];
    public IReadOnlyList<V1ExportRow> Rows { get; init; } = [];
    public required V1ExportCalibration Calibration { get; init; }
    public required double TotalIntegrationSeconds { get; init; }
    public int? Bortle { get; init; }

    public required int RowsPage { get; init; }
    public required int RowsPageSize { get; init; }
    public required int RowsTotal { get; init; }

    /// <summary>The page of rows that follows, or null when these are the last.</summary>
    public int? RowsNextPage { get; init; }

    public static McpExport From(V1Export export, int page, int pageSize)
    {
        var rows = McpPage<V1ExportRow>.Slice(export.Rows, page, pageSize);
        return new McpExport
        {
            TargetName = export.TargetName,
            CatalogId = export.CatalogId,
            Equipment = export.Equipment,
            Dates = export.Dates,
            Rows = rows.Items,
            Calibration = export.Calibration,
            TotalIntegrationSeconds = export.TotalIntegrationSeconds,
            Bortle = export.Bortle,
            RowsPage = rows.Page,
            RowsPageSize = rows.PageSize,
            RowsTotal = rows.Total,
            RowsNextPage = rows.NextPage,
        };
    }
}

/// <summary>The answer of <c>update_notes</c>: the REST routes' <c>{"status": "ok"}</c>, and
/// which note was replaced, so a model that left the night out by mistake can see what it did.</summary>
public sealed record McpNotesUpdated
{
    public string Status { get; init; } = V1Status.Ok.Status;

    /// <summary><c>target</c> or <c>session</c>.</summary>
    public required string Scope { get; init; }
    public required string TargetId { get; init; }

    /// <summary>The night whose note was replaced; null for the target's own notes.</summary>
    public string? SessionDate { get; init; }

    /// <summary>True when the new text was empty and the note was removed.</summary>
    public required bool Cleared { get; init; }
}
