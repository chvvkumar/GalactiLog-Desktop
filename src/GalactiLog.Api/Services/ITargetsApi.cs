using GalactiLog.Api.V1;

namespace GalactiLog.Api.Services;

/// <summary>
/// The targets area of the API: everything addressed by a target id, and search. One
/// implementation serves both the REST routes and the MCP tools.
/// </summary>
/// <remarks>
/// The contract every area shares:
/// <list type="bullet">
/// <item>The route has already validated what it can without the database: a page is at least 1,
/// a page size is inside its limits, a sort key is one of the known ones, a date is a real
/// date. An implementation does not check these again.</item>
/// <item>An implementation throws <see cref="ApiException"/> for what only it can know, with the
/// web's wording: <c>ApiException.NotFound("Target not found")</c> for an id that names no
/// target. It never returns null.</item>
/// <item>Only resolved targets exist here. An unresolved group, whose id on the web would be
/// <c>obj:&lt;name&gt;</c>, is in no list, no count and no search result.</item>
/// <item>A merged-away target answers 404 <c>Target has been merged</c> where the web says so
/// (the detail and sessions routes) and <c>Target not found</c> elsewhere.</item>
/// <item>A field the desktop has no data for is null, never a placeholder.</item>
/// </list>
/// </remarks>
public interface ITargetsApi
{
    /// <summary>One page of targets with their cumulative totals. <c>total</c> counts every
    /// resolved target, not the page.</summary>
    Task<V1TargetPage> ListAsync(TargetListQuery query, CancellationToken ct);

    /// <exception cref="ApiException">404 <c>Target not found</c>; 404
    /// <c>No images found for this target</c> for a target with no light frames.</exception>
    Task<V1TargetDetail> GetAsync(Guid targetId, CancellationToken ct);

    /// <summary>One entry per night the target has light frames on, in the order the web
    /// application's target detail lists its sessions.</summary>
    /// <exception cref="ApiException">As <see cref="GetAsync"/>.</exception>
    Task<IReadOnlyList<V1SessionSummary>> ListSessionsAsync(Guid targetId, CancellationToken ct);

    /// <exception cref="ApiException">404 <c>Target not found</c>; 404
    /// <c>No images found for this session</c> for a night the target has no light frames on.</exception>
    Task<V1SessionDetail> GetSessionAsync(Guid targetId, DateOnly date, CancellationToken ct);

    /// <summary>The target's light frames in capture order, frames with no capture time last,
    /// ties broken by id.</summary>
    /// <param name="page">At least 1.</param>
    /// <param name="pageSize">1 to <see cref="ApiLimits.MaxFramePageSize"/>.</param>
    /// <param name="nights">The imaging nights to keep (<c>session_date</c>, inclusive);
    /// <see cref="NightRange.All"/> for every frame. The total counts the frames kept.</param>
    /// <exception cref="ApiException">404 <c>Target not found</c>.</exception>
    Task<V1FramePage> ListFramesAsync(Guid targetId, int page, int pageSize, NightRange nights, CancellationToken ct);

    /// <summary>As <see cref="ListFramesAsync(Guid, int, int, NightRange, CancellationToken)"/>, also kept to the
    /// frames of one telescope, one camera, or both; <c>total</c> counts the frames kept. The REST
    /// route never asks for this: the web's frames route has no such filter.</summary>
    /// <param name="rig">The telescope and camera to keep. Each is matched on its canonical name
    /// without regard to case, an alias standing for its canonical name; a null or blank name
    /// keeps every one.</param>
    /// <exception cref="ApiException">404 <c>Target not found</c>.</exception>
    Task<V1FramePage> ListFramesAsync(Guid targetId, int page, int pageSize, NightRange nights, FrameRigFilter rig, CancellationToken ct);

    /// <summary>The acquisition summary the AstroBin export is built from.</summary>
    /// <param name="sessions">The nights to include, or null for all of them. A night the target
    /// has no frames on contributes nothing.</param>
    /// <exception cref="ApiException">404 <c>Target not found</c>.</exception>
    Task<V1Export> ExportAsync(Guid targetId, IReadOnlyList<DateOnly>? sessions, CancellationToken ct);

    /// <summary>The target's most recent light frame thumbnail, falling back to its reference
    /// thumbnail. The bytes come from <see cref="Ports.IThumbnailSource"/>; no path leaves the
    /// service.</summary>
    /// <exception cref="ApiException">404 <c>Target not found</c>, 404
    /// <c>Thumbnail not found</c>.</exception>
    Task<V1Thumbnail> GetThumbnailAsync(Guid targetId, CancellationToken ct);

    /// <summary>Targets matching a name, best first.</summary>
    /// <param name="q">Not empty.</param>
    /// <param name="limit">1 to <see cref="ApiLimits.MaxSearchLimit"/>.</param>
    Task<IReadOnlyList<V1SearchHit>> SearchAsync(string q, int limit, CancellationToken ct);
}

/// <summary>The target list's paging and order, already validated.</summary>
/// <param name="Page">At least 1.</param>
/// <param name="PageSize">1 to <see cref="ApiLimits.MaxTargetPageSize"/>.</param>
/// <param name="Nights">The imaging nights counted. With a bound, every total of a listed target
/// (integration, frames, filter totals, equipment, first and last night) covers only its frames in
/// the window, a target with none there is left out, and <c>total</c> counts the targets left.</param>
public sealed record TargetListQuery(
    int Page = 1,
    int PageSize = ApiLimits.DefaultTargetPageSize,
    TargetSort SortBy = TargetSort.Integration,
    bool Descending = true,
    NightRange Nights = default);

/// <summary>An inclusive range of imaging nights, compared with each frame's
/// <c>session_date</c>. Either bound may be open; <see cref="All"/> has neither. A bound after
/// the other selects nothing; the MCP tools refuse that before they get here.</summary>
public readonly record struct NightRange(DateOnly? From = null, DateOnly? To = null)
{
    public static NightRange All => default;

    /// <summary>True when either bound is set, so totals describe a window, not everything.</summary>
    public bool IsBounded => From is not null || To is not null;
}

/// <summary>The rig a frame list is kept to: a telescope, a camera, or both. Null keeps every
/// one.</summary>
public sealed record FrameRigFilter(string? Telescope = null, string? Camera = null);

/// <summary>The web's four <c>sort_by</c> values: <c>integration</c>, <c>lastSession</c>,
/// <c>name</c>, <c>equipment</c>.</summary>
public enum TargetSort { Integration, LastSession, Name, Equipment }
