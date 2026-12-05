using System.Globalization;
using GalactiLog.Api.Services.Library;
using GalactiLog.Api.V1;
using GalactiLog.Core.Integrations;
using GalactiLog.Data;
using GalactiLog.Data.Queries;

namespace GalactiLog.Api.Services;

// The library area: nights, the stats overview, guiding and mosaics, each the web's public model
// built from the query the matching desktop page already reads. Nothing here is cached: a call
// runs its query, so an answer is never older than the request.
//
// What the desktop answers differently from the web, each for a stated reason:
//
// Nights without a year. The web filters on capture_date over the last 365 days and groups on
// session_date; this reads whole nights whose session_date is on or after the day 365 days ago
// (UTC), which is StatsQuery.Calendar's one bounded range.
//
// Stats. filter_usage, cameras and telescopes are canonical names, folded through the alias map
// as the Statistics page folds them. site comes from the observer coordinates and the Bortle
// class in the settings: the desktop never reads coordinates out of a FITS header (StatsModels,
// questions.md Q14). top_targets joins the targets table, so a name that never resolved (an
// obj: group on the dashboard) is not in it, and the entries carry a name and no id.
//
// Mosaics. See MosaicProjection.
public sealed class LibraryApi : ILibraryApi, IDisposable
{
    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>The web's rolling window for <c>/nights</c> with no year.</summary>
    private const int RollingWindowDays = 365;

    private readonly SettingsStore _settings;
    private readonly TimeProvider _time;

    // The App holds an alias map cache of its own, which does not cross the host boundary. This
    // one follows the same SettingsStore, so a filter or equipment alias saved in the window
    // invalidates both, and it goes when the server's container does.
    private readonly AliasMapCache _aliases;
    private readonly StatsQuery _stats;
    private readonly GuidingStatsQuery _guiding;
    private readonly MosaicQueries _mosaics;
    private readonly MosaicPointingQuery _pointing;
    private readonly NightRigQuery _nightRigs;

    public LibraryApi(DatabaseConnectionString database, SettingsStore settings, TimeProvider time)
    {
        _settings = settings;
        _time = time;
        _aliases = new AliasMapCache(settings);
        _guiding = new GuidingStatsQuery(database, _aliases, () => settings.GetGeneral().Phd2ProfileMap);
        _stats = new StatsQuery(database, _aliases, _guiding);
        _mosaics = new MosaicQueries(database, _aliases);
        _pointing = new MosaicPointingQuery(database);
        _nightRigs = new NightRigQuery(database, _aliases);
    }

    public void Dispose() => _aliases.Dispose();

    public Task<IReadOnlyList<V1Night>> ListNightsAsync(int? year, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        DateOnly from;
        DateOnly to;

        // The web reads `if year:`, so a year of 0 is no year at all.
        if (year is { } wanted && wanted != 0)
        {
            if (wanted < DateOnly.MinValue.Year || wanted > DateOnly.MaxValue.Year)
            {
                // A year no night can fall in. The web answers an empty list, not a refusal.
                return Task.FromResult<IReadOnlyList<V1Night>>([]);
            }

            from = new DateOnly(wanted, 1, 1);
            to = new DateOnly(wanted, 12, 31);
        }
        else
        {
            from = DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime.AddDays(-RollingWindowDays));
            to = DateOnly.MaxValue;
        }

        return Task.FromResult(Nights(from, to));
    }

    public Task<IReadOnlyList<V1Night>> ListNightsBetweenAsync(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        return Task.FromResult(Nights(from ?? DateOnly.MinValue, to ?? DateOnly.MaxValue));
    }

    private IReadOnlyList<V1Night> Nights(DateOnly from, DateOnly to)
        => [.. _stats.Calendar(from, to).Select(night => new V1Night
        {
            Date = night.Date.ToString(DateFormat, CultureInfo.InvariantCulture),
            IntegrationSeconds = Finite.OrZero(night.IntegrationSeconds),
            Targets = night.TargetCount,
            Frames = night.FrameCount,
        })];

    public Task<IReadOnlyDictionary<string, IReadOnlyList<V1NightRig>>> ListNightRigsAsync(
        IReadOnlyCollection<DateOnly> nights, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // In date order, so the keys are written in the order the nights are.
        var byNight = new Dictionary<string, IReadOnlyList<V1NightRig>>(StringComparer.Ordinal);
        foreach (var night in _nightRigs.Read(nights).GroupBy(rig => rig.Night))
        {
            byNight[night.Key.ToString(DateFormat, CultureInfo.InvariantCulture)] =
            [
                .. night.Select(rig => new V1NightRig
                {
                    Telescope = rig.Telescope,
                    Camera = rig.Camera,
                    IntegrationSeconds = Finite.OrZero(rig.IntegrationSeconds),
                    Frames = rig.FrameCount,
                    Targets =
                    [
                        .. rig.Targets.Select(target => new V1NightRigTarget
                        {
                            TargetId = target.TargetId?.ToString("D"),
                            Name = target.Name,
                            IntegrationSeconds = Finite.OrZero(target.IntegrationSeconds),
                            Frames = target.FrameCount,
                        }),
                    ],
                }),
            ];
        }

        return Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<V1NightRig>>>(byNight);
    }

    public Task<V1StatsOverview> GetStatsAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var stats = _stats.Get();
        var general = _settings.GetGeneral();

        // Insertion order is the order written, and the web's chart reads most-used first.
        var filterUsage = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var filter in stats.FilterUsage)
        {
            filterUsage[filter.FilterName] = Finite.OrZero(filter.IntegrationSeconds);
        }

        var site = new V1StatsSite
        {
            Latitude = Finite.OrNull(general.ObserverLatitude),
            Longitude = Finite.OrNull(general.ObserverLongitude),
            Bortle = IntegrationSettings.ReadBortle(general.AstroBinBortle),
        };

        return Task.FromResult(new V1StatsOverview
        {
            Totals = new V1StatsTotals
            {
                Targets = stats.Overview.TargetCount,
                Frames = stats.Overview.TotalFrames,
                IntegrationSeconds = Finite.OrZero(stats.Overview.TotalIntegrationSeconds),

                // Distinct session_date over LIGHT frames, which is what the web counts beside its
                // overview and exactly the key set of RigsPerNight.
                Nights = stats.RigsPerNight.Count,
            },
            TopTargets = [.. stats.TopTargets.Select(target => new V1TopTarget
            {
                Name = target.PrimaryName,
                IntegrationSeconds = Finite.OrZero(target.IntegrationSeconds),
            })],
            FilterUsage = filterUsage,
            Cameras = Equipment(stats.Cameras),
            Telescopes = Equipment(stats.Telescopes),

            // The web's own rule: a longitude alone is not a site.
            Site = site.Latitude is not null || site.Bortle is not null ? site : null,
        });
    }

    public Task<V1Guiding> GetGuidingAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var guiding = _guiding.Get();
        return Task.FromResult(new V1Guiding
        {
            UnmappedSessionCount = guiding.UnmappedSessionCount,
            Rigs = [.. guiding.Rigs.Select(rig => new V1GuidingRig
            {
                Telescope = rig.Telescope,
                SessionCount = rig.SessionCount,
                GatedSessionCount = rig.GatedSessionCount,
                GuidedHours = Finite.OrZero(rig.GuidedHours),
                RmsTotalArcsec = Finite.OrNull(rig.RmsTotalArcsec),
                RmsRaArcsec = Finite.OrNull(rig.RmsRaArcsec),
                RmsDecArcsec = Finite.OrNull(rig.RmsDecArcsec),
                RmsTotalFilteredArcsec = Finite.OrNull(rig.RmsTotalFilteredArcsec),
                RaDecRatio = Finite.OrNull(rig.RaDecRatio),
                SettleMedianS = Finite.OrNull(rig.SettleMedianS),
                ExposureMsValues = rig.ExposureMsValues,
            })],
            AltitudeBands = [.. guiding.AltitudeBands.Select(band => new V1GuidingAltitudeBand
            {
                Telescope = band.Telescope,
                Band = BandLabel(band.Band),
                SessionCount = band.SessionCount,
                RmsTotalArcsec = Finite.OrNull(band.RmsTotalArcsec),
                RmsRaArcsec = Finite.OrNull(band.RmsRaArcsec),
                RmsDecArcsec = Finite.OrNull(band.RmsDecArcsec),
            })],
        });
    }

    public Task<IReadOnlyList<V1MosaicSummary>> ListMosaicsAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // The list read carries neither a mosaic's notes nor its panels' integration, which the
        // completion figure is made of, so each summary is projected from the detail read.
        //
        // ponytail: one detail read per mosaic. A library holds a handful of mosaics and a detail
        // read is a few statements over the contributing targets' frames, so this is tens of
        // milliseconds. Upgrade path if a library ever holds hundreds: a per-panel integration
        // column on MosaicQueries.List, never a cache here.
        var summaries = new List<V1MosaicSummary>();
        foreach (var row in _mosaics.List())
        {
            ct.ThrowIfCancellationRequested();

            // Null when the mosaic was deleted between the two reads: it is simply not listed.
            if (_mosaics.Detail(row.Id) is { } detail)
            {
                summaries.Add(MosaicProjection.Summary(detail));
            }
        }

        return Task.FromResult<IReadOnlyList<V1MosaicSummary>>(summaries);
    }

    public Task<V1MosaicDetail> GetMosaicAsync(Guid mosaicId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var detail = _mosaics.Detail(mosaicId) ?? throw ApiException.NotFound("Mosaic not found");
        return Task.FromResult(MosaicProjection.Detail(detail, _pointing.Get(mosaicId)));
    }

    private static IReadOnlyList<V1EquipmentCount> Equipment(IReadOnlyList<EquipmentInventoryItem> items)
        => [.. items.Select(item => new V1EquipmentCount
        {
            Name = item.Name,
            FrameCount = item.FrameCount,
            IntegrationSeconds = Finite.OrZero(item.IntegrationSeconds),
        })];

    // The web's three literals (phd2_stats.py's ALTITUDE_BANDS), which are the wire values.
    private static string BandLabel(GuidingAltitudeBand band) => band switch
    {
        GuidingAltitudeBand.Below30 => "<30",
        GuidingAltitudeBand.From30To60 => "30-60",
        _ => ">60",
    };
}
