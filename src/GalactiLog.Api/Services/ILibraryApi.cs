using GalactiLog.Api.V1;

namespace GalactiLog.Api.Services;

/// <summary>
/// The library area of the API: what is not addressed by a target. The contract is
/// <see cref="ITargetsApi"/>'s.
/// </summary>
public interface ILibraryApi
{
    /// <summary>One entry per night with light frames, in date order.</summary>
    /// <param name="year">Only that year's nights, or null for the last 365 days, as the web does.</param>
    Task<IReadOnlyList<V1Night>> ListNightsAsync(int? year, CancellationToken ct);

    /// <summary>
    /// Every night with light frames between two dates, both inclusive, in date order. A null
    /// bound is open, so two nulls give the whole library. The REST route never asks for this;
    /// it is what lets an MCP tool answer over more than the rolling year.
    /// </summary>
    Task<IReadOnlyList<V1Night>> ListNightsBetweenAsync(DateOnly? from, DateOnly? to, CancellationToken ct);

    /// <summary>
    /// What each rig captured on each of the given nights, keyed by the night written
    /// <c>yyyy-MM-dd</c>: the night's light frames split by canonical telescope and camera, the
    /// most integration first, each with its targets. The frames are the ones the night's
    /// <see cref="V1Night"/> counts, so a night's rigs sum to its integration and frames. A night
    /// with no light frame has no key. The REST route never asks for this.
    /// </summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<V1NightRig>>> ListNightRigsAsync(
        IReadOnlyCollection<DateOnly> nights, CancellationToken ct);

    /// <summary>The slim library overview. <c>site</c> is null unless a latitude or a Bortle
    /// class is set.</summary>
    Task<V1StatsOverview> GetStatsAsync(CancellationToken ct);

    /// <summary>Guiding performance per rig and per altitude band. A library with no guide logs
    /// answers zero and two empty lists.</summary>
    Task<V1Guiding> GetGuidingAsync(CancellationToken ct);

    Task<IReadOnlyList<V1MosaicSummary>> ListMosaicsAsync(CancellationToken ct);

    /// <exception cref="ApiException">404 <c>Mosaic not found</c>.</exception>
    Task<V1MosaicDetail> GetMosaicAsync(Guid mosaicId, CancellationToken ct);
}
