using GalactiLog.Api.Services;
using GalactiLog.Api.V1;

namespace GalactiLog.Api.Tests.TestSupport;

// The three areas the MCP tools read and write, as fakes a test fills: each answers with what
// it was given, records what a tool passed down, and throws what the test tells it to.

internal sealed class McpFakeTargetsApi : ITargetsApi
{
    public static readonly Guid Known = Guid.Parse("3f2504e0-4f89-41d3-9a0c-0305e82c3301");

    public List<object?[]> Calls { get; } = [];

    public Exception? Throw { get; set; }

    public int TargetTotal { get; set; } = 1;

    public int FrameTotal { get; set; } = 3;

    public List<V1SessionSummary> Sessions { get; set; } =
    [
        new() { Date = "2026-03-14", Frames = 40, IntegrationSeconds = 12000, Filters = ["Hα", "OIII"], Equipment = ["Esprit 100", "ASI2600MM"] },
        new() { Date = "2026-03-15", Frames = 20, IntegrationSeconds = 6000, Filters = ["Hα"] },
    ];

    public List<V1SearchHit> Hits { get; set; } = [new() { Id = Known.ToString(), Name = "M 31", OtherNames = ["NGC 224"], Match = "name" }];

    public List<V1ExportRow> ExportRows { get; set; } =
    [
        new() { Date = "2026-03-14", Filter = "Hα", Frames = 40, ExposureSeconds = 300, TotalSeconds = 12000, Gain = 100 },
    ];

    private T Record<T>(T result, params object?[] call)
    {
        Calls.Add(call);
        return Throw is null ? result : throw Throw;
    }

    private static void RequireKnown(Guid id)
    {
        if (id != Known)
        {
            throw ApiException.NotFound("Target not found");
        }
    }

    public Task<V1TargetPage> ListAsync(TargetListQuery query, CancellationToken ct)
        => Task.FromResult(Record(
            new V1TargetPage { Items = [Summary()], Page = query.Page, PageSize = query.PageSize, Total = TargetTotal },
            "list", query));

    public Task<V1TargetDetail> GetAsync(Guid targetId, CancellationToken ct)
    {
        RequireKnown(targetId);
        return Task.FromResult(Record(
            new V1TargetDetail
            {
                Id = targetId.ToString(), Name = "M 31", Position = new V1Position { Ra = 10.68, Dec = 41.27 },
                TotalIntegrationSeconds = 18000, TotalFrames = 60, SessionCount = 2, Notes = "Core is easy to blow out.",
            },
            "get", targetId));
    }

    public Task<IReadOnlyList<V1SessionSummary>> ListSessionsAsync(Guid targetId, CancellationToken ct)
    {
        RequireKnown(targetId);
        return Task.FromResult(Record<IReadOnlyList<V1SessionSummary>>(Sessions, "sessions", targetId));
    }

    public Task<V1SessionDetail> GetSessionAsync(Guid targetId, DateOnly date, CancellationToken ct)
    {
        RequireKnown(targetId);
        return Task.FromResult(Record(
            new V1SessionDetail
            {
                TargetName = "M 31", Date = date.ToString("yyyy-MM-dd"), Frames = 40, IntegrationSeconds = 12000,
                MedianHfr = 2.1, Notes = "Thin cloud after 2am.",
            },
            "session", targetId, date));
    }

    public Task<V1FramePage> ListFramesAsync(Guid targetId, int page, int pageSize, NightRange nights, CancellationToken ct)
    {
        RequireKnown(targetId);
        var first = (page - 1) * pageSize;
        List<V1Frame> items =
        [
            .. Enumerable.Range(first, Math.Clamp(FrameTotal - first, 0, pageSize))
                .Select(index => new V1Frame { Id = new Guid(index + 1, 0, 0, new byte[8]).ToString(), SessionDate = "2026-03-14", Filter = "Hα", Hfr = 2.0 }),
        ];
        return Task.FromResult(Record(
            new V1FramePage { Items = items, Page = page, PageSize = pageSize, Total = FrameTotal },
            "frames", targetId, page, pageSize, nights));
    }

    // One frame of the chosen rig, so a test can see the filter was passed down and the page
    // describes what was kept.
    public Task<V1FramePage> ListFramesAsync(Guid targetId, int page, int pageSize, NightRange nights, FrameRigFilter rig, CancellationToken ct)
    {
        RequireKnown(targetId);
        List<V1Frame> items = page == 1
            ? [new V1Frame { Id = new Guid(1, 0, 0, new byte[8]).ToString(), Telescope = rig.Telescope, Camera = rig.Camera }]
            : [];
        return Task.FromResult(Record(
            new V1FramePage { Items = items, Page = page, PageSize = pageSize, Total = 1 },
            "frames_rig", targetId, page, pageSize, rig));
    }

    public Task<V1Export> ExportAsync(Guid targetId, IReadOnlyList<DateOnly>? sessions, CancellationToken ct)
    {
        RequireKnown(targetId);
        return Task.FromResult(Record(
            new V1Export
            {
                TargetName = "M 31", CatalogId = "M 31", Dates = ["2026-03-14"], Rows = ExportRows,
                Equipment = [new V1ExportEquipment { Telescope = "Esprit 100", Camera = "ASI2600MM" }],
                Calibration = new V1ExportCalibration { Darks = 30, Flats = 20, Bias = 0 },
                TotalIntegrationSeconds = 12000, Bortle = 4,
            },
            "export", targetId, sessions));
    }

    public Task<V1Thumbnail> GetThumbnailAsync(Guid targetId, CancellationToken ct)
    {
        RequireKnown(targetId);
        return Task.FromResult(Record(new V1Thumbnail([0xFF, 0xD8, 0xFF, 0xD9]), "thumbnail", targetId));
    }

    public Task<IReadOnlyList<V1SearchHit>> SearchAsync(string q, int limit, CancellationToken ct)
        => Task.FromResult(Record<IReadOnlyList<V1SearchHit>>([.. Hits.Take(limit)], "search", q, limit));

    private static V1TargetSummary Summary() => new()
    {
        Id = Known.ToString(),
        Name = "M 31",
        Position = new V1Position { Ra = 10.68, Dec = 41.27 },
        TotalIntegrationSeconds = 18000,
        TotalFrames = 60,
        FilterTotals = new Dictionary<string, double> { ["Hα"] = 12000, ["OIII"] = 6000 },
        LastNight = "2026-03-15",
    };
}

internal sealed class McpFakeLibraryApi : ILibraryApi
{
    public static readonly Guid KnownMosaic = Guid.Parse("9b2d8a52-7c1e-4a0b-8f6d-2e5c1a7b4d10");

    public List<object?[]> Calls { get; } = [];

    public Exception? Throw { get; set; }

    // In date order, as the interface promises.
    public List<V1Night> Nights { get; set; } =
    [
        new() { Date = "2025-11-02", IntegrationSeconds = 3600, Targets = 1, Frames = 12 },
        new() { Date = "2026-03-14", IntegrationSeconds = 12000, Targets = 2, Frames = 40 },
        new() { Date = "2026-03-15", IntegrationSeconds = 6000, Targets = 1, Frames = 20 },
    ];

    public List<V1MosaicSummary> Mosaics { get; set; } =
    [
        new()
        {
            Id = KnownMosaic.ToString(), Name = "Cygnus Loop", PanelCount = 4, TotalIntegrationSeconds = 36000,
            TotalFrames = 120, CompletionPct = 62.5, FirstSession = "2025-08-01", LastSession = "2025-09-12",
        },
    ];

    private T Record<T>(T result, params object?[] call)
    {
        Calls.Add(call);
        return Throw is null ? result : throw Throw;
    }

    public Task<IReadOnlyList<V1Night>> ListNightsAsync(int? year, CancellationToken ct)
        => Task.FromResult(Record<IReadOnlyList<V1Night>>(
            [.. Nights.Where(night => year is null || night.Date.StartsWith($"{year:0000}-", StringComparison.Ordinal))],
            "nights", year));

    public Task<IReadOnlyList<V1Night>> ListNightsBetweenAsync(DateOnly? from, DateOnly? to, CancellationToken ct)
        => Task.FromResult(Record<IReadOnlyList<V1Night>>(
            [.. Nights.Where(night => string.CompareOrdinal(night.Date, (from ?? DateOnly.MinValue).ToString("yyyy-MM-dd")) >= 0
                && string.CompareOrdinal(night.Date, (to ?? DateOnly.MaxValue).ToString("yyyy-MM-dd")) <= 0)],
            "nights_between", from, to));

    // One rig per night asked for that the fake has, carrying the whole night.
    public Task<IReadOnlyDictionary<string, IReadOnlyList<V1NightRig>>> ListNightRigsAsync(
        IReadOnlyCollection<DateOnly> nights, CancellationToken ct)
    {
        var asked = nights.Select(night => night.ToString("yyyy-MM-dd")).ToHashSet(StringComparer.Ordinal);
        IReadOnlyDictionary<string, IReadOnlyList<V1NightRig>> rigs = Nights
            .Where(night => asked.Contains(night.Date))
            .ToDictionary(
                night => night.Date,
                night => (IReadOnlyList<V1NightRig>)
                [
                    new V1NightRig
                    {
                        Telescope = "Esprit 100", Camera = "ASI2600MM", IntegrationSeconds = night.IntegrationSeconds, Frames = night.Frames,
                        Targets = [new V1NightRigTarget { TargetId = McpFakeTargetsApi.Known.ToString(), Name = "M 31", IntegrationSeconds = night.IntegrationSeconds, Frames = night.Frames }],
                    },
                ],
                StringComparer.Ordinal);
        return Task.FromResult(Record(rigs, "night_rigs", nights));
    }

    public Task<V1StatsOverview> GetStatsAsync(CancellationToken ct)
        => Task.FromResult(Record(
            new V1StatsOverview
            {
                Totals = new V1StatsTotals { Targets = 7, Frames = 900, IntegrationSeconds = 270000, Nights = 31 },
                TopTargets = [new V1TopTarget { Name = "M 31", IntegrationSeconds = 18000 }],
                FilterUsage = new Dictionary<string, double> { ["Hα"] = 150000 },
                Cameras = [new V1EquipmentCount { Name = "ASI2600MM", FrameCount = 900, IntegrationSeconds = 270000 }],
            },
            "stats"));

    public Task<V1Guiding> GetGuidingAsync(CancellationToken ct)
        => Task.FromResult(Record(
            new V1Guiding
            {
                UnmappedSessionCount = 1,
                Rigs =
                [
                    new V1GuidingRig { Telescope = "Esprit 100", SessionCount = 12, GatedSessionCount = 10, GuidedHours = 55.5, RmsTotalArcsec = 0.62, ExposureMsValues = [2000] },
                ],
                AltitudeBands = [new V1GuidingAltitudeBand { Telescope = "Esprit 100", Band = "60-90", SessionCount = 8, RmsTotalArcsec = 0.55 }],
            },
            "guiding"));

    public Task<IReadOnlyList<V1MosaicSummary>> ListMosaicsAsync(CancellationToken ct)
        => Task.FromResult(Record<IReadOnlyList<V1MosaicSummary>>(Mosaics, "mosaics"));

    public Task<V1MosaicDetail> GetMosaicAsync(Guid mosaicId, CancellationToken ct)
    {
        if (mosaicId != KnownMosaic)
        {
            throw ApiException.NotFound("Mosaic not found");
        }

        return Task.FromResult(Record(
            new V1MosaicDetail
            {
                Id = mosaicId.ToString(), Name = "Cygnus Loop", TotalIntegrationSeconds = 36000, TotalFrames = 120,
                AvailableFilters = ["Hα", "OIII"],
                Panels =
                [
                    new V1MosaicPanel
                    {
                        PanelId = "5d0f0c7e-93c4-4f0e-a3c5-0c8b0e1d2f33", TargetId = McpFakeTargetsApi.Known.ToString(),
                        TargetName = "Veil P1", PanelLabel = "P1", SortOrder = 0,
                        Position = new V1Position { Ra = 312.75, Dec = 30.7 }, TotalIntegrationSeconds = 9000, TotalFrames = 30,
                    },
                ],
            },
            "mosaic", mosaicId));
    }
}

internal sealed class McpFakeNotesApi : INotesApi
{
    public List<object?[]> Calls { get; } = [];

    public Exception? Throw { get; set; }

    public Task UpdateTargetNotesAsync(Guid targetId, string? notes, CancellationToken ct)
    {
        Calls.Add(["target", targetId, notes]);
        return Throw is null ? Task.CompletedTask : throw Throw;
    }

    public Task UpdateSessionNotesAsync(Guid targetId, DateOnly date, string? notes, CancellationToken ct)
    {
        Calls.Add(["session", targetId, date, notes]);
        return Throw is null ? Task.CompletedTask : throw Throw;
    }
}
