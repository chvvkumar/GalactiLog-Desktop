using GalactiLog.Api.Services;
using GalactiLog.Api.V1;

namespace GalactiLog.Api.Tests.TestSupport;

// Records what the routes pass down, and answers with small fixed values or with whatever the
// test tells it to throw.
internal sealed class FakeTargetsApi : ITargetsApi
{
    public static readonly Guid Known = Guid.Parse("3f2504e0-4f89-41d3-9a0c-0305e82c3301");

    public List<object?[]> Calls { get; } = [];

    public Exception? Throw { get; set; }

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
            new V1TargetPage { Items = [Summary()], Page = query.Page, PageSize = query.PageSize, Total = 1 },
            "list", query));

    public Task<V1TargetDetail> GetAsync(Guid targetId, CancellationToken ct)
    {
        RequireKnown(targetId);
        return Task.FromResult(Record(
            new V1TargetDetail
            {
                Id = targetId.ToString(), Name = "M 31", Position = new V1Position { Ra = 10.68, Dec = 41.27 },
                TotalIntegrationSeconds = 3600, TotalFrames = 12,
            },
            "get", targetId));
    }

    public Task<IReadOnlyList<V1SessionSummary>> ListSessionsAsync(Guid targetId, CancellationToken ct)
    {
        RequireKnown(targetId);
        return Task.FromResult(Record<IReadOnlyList<V1SessionSummary>>([], "sessions", targetId));
    }

    public Task<V1SessionDetail> GetSessionAsync(Guid targetId, DateOnly date, CancellationToken ct)
    {
        RequireKnown(targetId);
        return Task.FromResult(Record(
            new V1SessionDetail { TargetName = "M 31", Date = date.ToString("yyyy-MM-dd"), Frames = 1, IntegrationSeconds = 300 },
            "session", targetId, date));
    }

    public Task<V1FramePage> ListFramesAsync(Guid targetId, int page, int pageSize, NightRange nights, CancellationToken ct)
    {
        RequireKnown(targetId);
        return Task.FromResult(Record(
            new V1FramePage { Items = [], Page = page, PageSize = pageSize, Total = 0 },
            "frames", targetId, page, pageSize));
    }

    public Task<V1FramePage> ListFramesAsync(Guid targetId, int page, int pageSize, NightRange nights, FrameRigFilter rig, CancellationToken ct)
    {
        RequireKnown(targetId);
        return Task.FromResult(Record(
            new V1FramePage { Items = [], Page = page, PageSize = pageSize, Total = 0 },
            "frames_rig", targetId, page, pageSize, rig));
    }

    public Task<V1Export> ExportAsync(Guid targetId, IReadOnlyList<DateOnly>? sessions, CancellationToken ct)
    {
        RequireKnown(targetId);
        return Task.FromResult(Record(
            new V1Export
            {
                TargetName = "M 31", Calibration = new V1ExportCalibration { Darks = 0, Flats = 0, Bias = 0 },
                TotalIntegrationSeconds = 0,
            },
            "export", targetId, sessions));
    }

    public Task<V1Thumbnail> GetThumbnailAsync(Guid targetId, CancellationToken ct)
    {
        RequireKnown(targetId);
        return Task.FromResult(Record(new V1Thumbnail([0xFF, 0xD8, 0xFF, 0xD9]), "thumbnail", targetId));
    }

    public Task<IReadOnlyList<V1SearchHit>> SearchAsync(string q, int limit, CancellationToken ct)
        => Task.FromResult(Record<IReadOnlyList<V1SearchHit>>(
            [new V1SearchHit { Id = Known.ToString(), Name = "M 31", Match = "name" }],
            "search", q, limit));

    private static V1TargetSummary Summary() => new()
    {
        Id = Known.ToString(),
        Name = "M 31",
        Position = new V1Position(),
        TotalIntegrationSeconds = 3600,
        TotalFrames = 12,
        FilterTotals = new Dictionary<string, double> { ["Hα"] = 1800, ["OIII"] = 1800 },
    };
}
