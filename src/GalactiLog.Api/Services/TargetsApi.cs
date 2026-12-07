using GalactiLog.Api.Ports;
using GalactiLog.Api.Services.Targets;
using GalactiLog.Api.V1;
using GalactiLog.Core.Integrations;
using GalactiLog.Core.Metrics;
using GalactiLog.Core.Settings;
using GalactiLog.Data;
using GalactiLog.Data.Queries;
using Microsoft.Extensions.Logging;

namespace GalactiLog.Api.Services;

// The targets area: the web's /api/v1 target routes over the desktop's own queries.
//
// The header, the totals and the session list of one target are TargetDetailQuery's, the same
// read the Target detail page makes, so the API and the page cannot report different figures for
// a target. Everything else (the list, the frames, one night, the export, the thumbnail and the
// search) is TargetApiQuery, which reads resolved targets only and never a file path.
//
// Every V1 record is built by hand, field by field, and every double goes through V1Values: what
// leaves the API is chosen here, and a NaN never reaches the serializer.
public sealed class TargetsApi : ITargetsApi, IDisposable
{
    private readonly SettingsStore _settings;
    private readonly IThumbnailSource _thumbnails;
    private readonly ILogger<TargetsApi> _logger;
    private readonly AliasMapCache _aliases;
    private readonly TargetApiQuery _targets;
    private readonly TargetDetailQuery _detail;
    private readonly TargetGradeQuery _grades;

    public TargetsApi(
        DatabaseConnectionString database,
        SettingsStore settings,
        IThumbnailSource thumbnails,
        ILogger<TargetsApi> logger)
    {
        _settings = settings;
        _thumbnails = thumbnails;
        _logger = logger;

        // The server's own alias map, kept current by the same settings hook the App's is: the
        // App's cache lives in a container this assembly cannot see.
        _aliases = new AliasMapCache(settings);
        _targets = new TargetApiQuery(database, _aliases);
        _detail = new TargetDetailQuery(database, _aliases, () => settings.GetGeneral().Phd2ProfileMap);

        // The frame grade of the Target detail page. The rig baselines are this server's own cache
        // for the same reason the alias map is; a scan is picked up when its five minute TTL runs out.
        _grades = new TargetGradeQuery(database, _aliases, new RigBaselinesCache(database, _aliases));
    }

    public void Dispose() => _aliases.Dispose();

    public Task<V1TargetPage> ListAsync(TargetListQuery query, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var sort = query.SortBy switch
        {
            TargetSort.LastSession => TargetApiSort.LastSession,
            TargetSort.Name => TargetApiSort.Name,
            TargetSort.Equipment => TargetApiSort.Equipment,
            _ => TargetApiSort.Integration,
        };

        var page = _targets.List(sort, query.Descending, query.Page, query.PageSize, query.Nights.From, query.Nights.To);
        return Task.FromResult(new V1TargetPage
        {
            Items = [.. page.Rows.Select(Summary)],
            Page = query.Page,
            PageSize = query.PageSize,
            Total = page.Total,
            TotalsScope = query.Nights.IsBounded ? V1TargetPage.MatchingFrames : V1TargetPage.AllFrames,
        });
    }

    public Task<V1TargetDetail> GetAsync(Guid targetId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (target, detail) = RequireDetail(targetId);
        var header = detail.Header;
        var totals = detail.Totals;
        var usable = Usable(targetId, totals.IntegrationSecondsByFilter);

        return Task.FromResult(new V1TargetDetail
        {
            Id = Id(targetId),
            Name = header.PrimaryName,
            OtherNames = header.Aliases,
            CatalogId = target.CatalogId,
            CommonName = target.CommonName,
            Position = Position(header.Ra, header.Dec),
            ObjectType = header.ObjectType,
            TotalIntegrationSeconds = V1Values.FiniteOrZero(totals.IntegrationSeconds),
            TotalFrames = totals.FrameCount,
            FilterTotals = FilterTotals(totals.IntegrationSecondsByFilter),
            Equipment = totals.Equipment,
            FirstNight = V1Values.Night(totals.FirstSessionDate),
            LastNight = V1Values.Night(totals.LastSessionDate),
            Constellation = header.Constellation,
            VMag = V1Values.Finite(header.VMag),
            SurfaceBrightness = V1Values.Finite(header.SurfaceBrightness),

            // The desktop's targets table stores no distance.
            DistancePc = null,
            SizeMajor = V1Values.Finite(header.SizeMajor),
            SizeMinor = V1Values.Finite(header.SizeMinor),

            // The catalog's angle, else the rotation the most recent frame recorded, as the web
            // falls back.
            PositionAngle = V1Values.Finite(header.PositionAngle) ?? V1Values.Finite(_targets.LatestFrameRotation(targetId)),
            SessionCount = totals.SessionCount,
            FiltersUsed = [.. totals.FiltersUsed.Order(StringComparer.Ordinal)],
            AvgHfr = V1Values.Finite(totals.AvgHfr),
            AvgHfrArcsec = V1Values.Finite(totals.AvgHfrArcsec),
            AvgFwhmArcsec = V1Values.Finite(totals.AvgFwhm),
            AvgEccentricity = V1Values.Finite(totals.AvgEccentricity),
            AvgGuidingRmsArcsec = V1Values.Finite(totals.AvgGuidingRmsArcsec),
            AvgDetectedStars = V1Values.Finite(totals.AvgDetectedStars),
            CatalogDescription = header.SacDescription,
            CatalogNotes = header.SacNotes,
            Notes = header.Notes,

            // Read over the same frames as the totals above (LIGHT, resolved to this target), so
            // the entries sum to them.
            RigTotals =
            [
                .. _targets.RigTotals(targetId).Select(row => new V1RigTotal
                {
                    Telescope = row.Telescope,
                    Camera = row.Camera,
                    Filter = row.Filter,
                    IntegrationSeconds = V1Values.FiniteOrZero(row.IntegrationSeconds),
                    Frames = row.FrameCount,
                }),
            ],

            UsableIntegrationSeconds = V1Values.FiniteOrZero(usable.Seconds),
            UsableFrames = usable.Frames,
            UsableFilterTotals = FilterTotals(usable.SecondsByFilter),
            UsableFilterFrames = usable.FramesByFilter,
        });
    }

    public Task<IReadOnlyList<V1SessionSummary>> ListSessionsAsync(Guid targetId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (_, detail) = RequireDetail(targetId);

        // Newest night first, which is the order the query already returns and the web lists.
        IReadOnlyList<V1SessionSummary> sessions =
        [
            .. detail.Sessions.Select(session => new V1SessionSummary
            {
                Date = V1Values.Night(session.SessionDate),
                Frames = session.FrameCount,
                IntegrationSeconds = V1Values.FiniteOrZero(session.IntegrationSeconds),
                Filters = [.. session.FiltersUsed.Order(StringComparer.Ordinal)],

                // The night's first frame's rig, telescope then camera, as the web lists it.
                Equipment = [.. new[] { session.Telescope, session.Camera }.Where(name => !string.IsNullOrEmpty(name)).Select(name => name!)],
            }),
        ];
        return Task.FromResult(sessions);
    }

    public Task<V1SessionDetail> GetSessionAsync(Guid targetId, DateOnly date, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var target = RequireTarget(targetId);
        var session = _targets.Session(targetId, date);
        if (session.Frames.Count == 0)
        {
            throw ApiException.NotFound("No images found for this session");
        }

        return Task.FromResult(SessionProjection.Build(
            target.PrimaryName, date, session.Frames, session.Notes, session.Offset, _aliases.Current));
    }

    public Task<V1FramePage> ListFramesAsync(Guid targetId, int page, int pageSize, NightRange nights, CancellationToken ct)
        => ListFramesAsync(targetId, page, pageSize, nights, new FrameRigFilter(), ct);

    public Task<V1FramePage> ListFramesAsync(Guid targetId, int page, int pageSize, NightRange nights, FrameRigFilter rig, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        RequireTarget(targetId);
        var map = _aliases.Current;
        var frames = _targets.Frames(targetId, page, pageSize, rig.Telescope, rig.Camera, nights.From, nights.To);

        // The page's nights, each graded over all its frames: the baselines are the night's.
        var (baseline, axes) = GradeSettings();
        var grades = _grades
            .Grade(targetId, baseline, axes, frames.Frames.Select(frame => frame.SessionDate).OfType<DateOnly>().ToHashSet())
            .ToDictionary(verdict => verdict.ImageId);

        return Task.FromResult(new V1FramePage
        {
            Items =
            [
                .. frames.Frames.Select(frame => new V1Frame
                {
                    Id = Id(frame.Id),
                    CaptureTime = V1Values.CaptureTime(frame.CaptureDate),
                    SessionDate = V1Values.Night(frame.SessionDate),

                    // The canonical filter name; the telescope and the camera are the stored
                    // spellings, as the web's frames carry them.
                    Filter = map.CanonicalFilter(frame.FilterUsed),
                    ExposureSeconds = V1Values.Finite(frame.ExposureTime),
                    Telescope = frame.Telescope,
                    Camera = frame.Camera,
                    Hfr = V1Values.Finite(frame.MedianHfr),
                    HfrStdev = V1Values.Finite(frame.HfrStdev),
                    FwhmArcsec = V1Values.Finite(frame.Fwhm),
                    Eccentricity = V1Values.Finite(frame.Eccentricity),
                    EccentricitySource = frame.EccentricitySource,
                    StarCount = frame.DetectedStars,
                    GuidingRmsArcsec = V1Values.Finite(frame.GuidingRmsArcsec),
                    GuidingRmsRaArcsec = V1Values.Finite(frame.GuidingRmsRaArcsec),
                    GuidingRmsDecArcsec = V1Values.Finite(frame.GuidingRmsDecArcsec),
                    GuidingRmsSource = frame.GuidingRmsSource,
                    AduMean = V1Values.Finite(frame.AduMean),
                    AduMedian = V1Values.Finite(frame.AduMedian),
                    AduStdev = V1Values.Finite(frame.AduStdev),
                    SkyQuality = V1Values.Finite(frame.SkyQuality),
                    Gain = frame.CameraGain,
                    SensorTemp = V1Values.Finite(frame.SensorTemp),
                    FocuserPosition = frame.FocuserPosition,
                    FocuserTemp = V1Values.Finite(frame.FocuserTemp),
                    AltitudeDeg = V1Values.Finite(frame.AltitudeDeg),
                    Airmass = V1Values.Finite(frame.Airmass),
                    AmbientTemp = V1Values.Finite(frame.AmbientTemp),
                    Humidity = V1Values.Finite(frame.Humidity),
                    CloudCover = V1Values.Finite(frame.CloudCover),

                    // The pointing as stored at ingest: header coordinates, never a plate solve,
                    // and the rotator's mechanical angle, not a sky position angle.
                    RaDeg = V1Values.Finite(frame.RaDeg),
                    DecDeg = V1Values.Finite(frame.DecDeg),
                    RotatorPosition = V1Values.Finite(frame.RotatorPosition),
                    PierSide = frame.PierSide,

                    GradeBand = BandText(grades.GetValueOrDefault(frame.Id)?.Band),
                    GradeScore = Score(grades.GetValueOrDefault(frame.Id)?.RowScore),
                }),
            ],
            Page = page,
            PageSize = pageSize,
            Total = frames.Total,
        });
    }

    public Task<V1Export> ExportAsync(Guid targetId, IReadOnlyList<DateOnly>? sessions, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var target = RequireTarget(targetId);
        var selected = ExportProjection.Select(_targets.AllFrames(targetId), sessions);
        var calibration = _targets.CalibrationCounts(ExportProjection.Cameras(selected));
        var general = _settings.GetGeneral();

        return Task.FromResult(ExportProjection.Build(
            target,
            selected,
            calibration,
            IntegrationSettings.ReadFilterIds(general.AstroBinFilterIdsDocument),
            IntegrationSettings.ReadBortle(general.AstroBinBortle),
            _aliases.Current));
    }

    public Task<V1Thumbnail> GetThumbnailAsync(Guid targetId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var target = RequireTarget(targetId);

        // The most recent frame's thumbnail, then the survey reference image. A stored path that
        // the cache no longer holds falls through to the next rather than failing the request.
        foreach (var path in new[] { _targets.LatestThumbnailPath(targetId), target.ReferenceThumbnailPath })
        {
            if (!string.IsNullOrEmpty(path) && _thumbnails.ReadBytes(path) is { Length: > 0 } bytes)
            {
                return Task.FromResult(new V1Thumbnail(bytes));
            }
        }

        // The id, never the path: a path in the log is still a path that left the database.
        _logger.LogDebug("No thumbnail could be read for target {TargetId}", targetId);
        throw ApiException.NotFound("Thumbnail not found");
    }

    public Task<IReadOnlyList<V1SearchHit>> SearchAsync(string q, int limit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        IReadOnlyList<V1SearchHit> hits =
        [
            .. _targets.Search(q, limit).Select(hit => new V1SearchHit
            {
                Id = Id(hit.Id),
                Name = hit.PrimaryName,
                OtherNames = hit.Aliases,
                Match = hit.MatchedOn,
                Score = V1Values.FiniteOrZero(hit.Score),
            }),
        ];
        return Task.FromResult(hits);
    }

    // ---- what only this service can refuse ---------------------------------------------

    // The routes other than the detail and the session list: a merged-away target is not there.
    private TargetApiIdentity RequireTarget(Guid targetId)
        => _targets.Find(targetId) is { IsMerged: false } target
            ? target
            : throw ApiException.NotFound("Target not found");

    // The detail and the session list, which tell a merged-away target from an unknown one and a
    // target with no light frame from both, in the web's order.
    private (TargetApiIdentity Target, TargetDetail Detail) RequireDetail(Guid targetId)
    {
        var target = _targets.Find(targetId) ?? throw ApiException.NotFound("Target not found");
        if (target.IsMerged)
        {
            throw ApiException.NotFound("Target has been merged");
        }

        var detail = _detail.Get(Id(targetId)) ?? throw ApiException.NotFound("No images found for this target");
        return (target, detail);
    }

    // ---- the pieces every route shares -------------------------------------------------

    private static V1TargetSummary Summary(TargetApiRow row) => new()
    {
        Id = Id(row.Target.Id),
        Name = row.Target.PrimaryName,
        OtherNames = row.Target.Aliases,
        CatalogId = row.Target.CatalogId,
        CommonName = row.Target.CommonName,
        Position = Position(row.Target.Ra, row.Target.Dec),
        ObjectType = row.Target.ObjectType,
        TotalIntegrationSeconds = V1Values.FiniteOrZero(row.IntegrationSeconds),
        TotalFrames = row.FrameCount,
        FilterTotals = FilterTotals(row.FilterTotals),
        Equipment = row.Equipment,
        FirstNight = V1Values.Night(row.FirstSession),
        LastNight = V1Values.Night(row.LastSession),
    };

    // The web's lower-case, hyphenated form, whatever form the database stores an id in.
    private static string Id(Guid id) => id.ToString("D");

    private static V1Position Position(double? ra, double? dec)
        => new() { Ra = V1Values.Finite(ra), Dec = V1Values.Finite(dec) };

    private static Dictionary<string, double> FilterTotals(IReadOnlyDictionary<string, double> seconds)
        => seconds.ToDictionary(pair => pair.Key, pair => V1Values.FiniteOrZero(pair.Value), StringComparer.Ordinal);

    // ---- the frame grade ---------------------------------------------------------------

    // The Target detail page's grade settings, read as the page reads them: the "Compare to"
    // baseline (session unless the user chose rig) and the default grade axes (all three unless
    // the user chose fewer). A night's own stored axes override the default inside the query.
    private (GradingBaseline Baseline, GradeAxes Axes) GradeSettings()
    {
        var page = _settings.GetDisplay().TargetPage;
        return (GradingBaselineText.Parse(page.GradingBaseline), GradeAxesText.Parse(page.GradeAxes) ?? GradeAxes.All);
    }

    // Every frame whose verdict is not reject, ungraded frames included, in total and per filter.
    // The per-filter keys are the raw totals' own keys, every one of them present, so a client can
    // set usable beside raw filter by filter; a frame with no filter is in the total only, as in
    // the raw totals.
    private (double Seconds, int Frames, Dictionary<string, double> SecondsByFilter, Dictionary<string, int> FramesByFilter)
        Usable(Guid targetId, IReadOnlyDictionary<string, double> rawByFilter)
    {
        var (baseline, axes) = GradeSettings();
        var keys = rawByFilter.Keys.ToDictionary(key => key, StringComparer.OrdinalIgnoreCase);
        var seconds = rawByFilter.Keys.ToDictionary(key => key, _ => 0d, StringComparer.Ordinal);
        var counts = rawByFilter.Keys.ToDictionary(key => key, _ => 0, StringComparer.Ordinal);
        var total = 0d;
        var frames = 0;

        foreach (var verdict in _grades.Grade(targetId, baseline, axes))
        {
            if (verdict.Band == QualityBand.Reject)
            {
                continue;
            }

            total += verdict.ExposureSeconds;
            frames++;
            if (verdict.FilterUsed is { } filter && keys.TryGetValue(filter, out var key))
            {
                seconds[key] += verdict.ExposureSeconds;
                counts[key]++;
            }
        }

        return (total, frames, seconds, counts);
    }

    private static string? BandText(QualityBand? band) => band switch
    {
        QualityBand.Better => "better",
        QualityBand.Neutral => "neutral",
        QualityBand.Watch => "watch",
        QualityBand.Reject => "reject",
        _ => null,
    };

    // The score on the scale the frame table prints: its formula can land a hair outside 0 to 100
    // at the clamp (50 - 16.7 x 3 is -0.1), and the band was already taken from the exact value.
    private static double? Score(double? score)
        => V1Values.Finite(score) is { } value ? Math.Clamp(value, 0d, 100d) : null;
}
