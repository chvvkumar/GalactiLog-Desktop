using GalactiLog.Data.Entities;

namespace GalactiLog.Data.Queries;

/// <summary>Equatorial coordinates in degrees, either of which may be unknown.</summary>
public sealed record SkyPoint(double? RaDeg, double? DecDeg);

/// <summary>Where a mosaic's panels and its contributing targets are on the sky.</summary>
/// <param name="Panels">By panel id: the median pointing of the LIGHT frames the panel counts.
/// A panel that counts no frame with both coordinates is absent.</param>
/// <param name="Targets">By target id: the catalogued position of every target with a row, of
/// either status, on some panel of the mosaic. A target with no row in <c>targets</c> is absent.
/// </param>
public sealed record MosaicPointing(
    IReadOnlyDictionary<Guid, SkyPoint> Panels,
    IReadOnlyDictionary<Guid, SkyPoint> Targets);

/// <summary>
/// Per-panel pointing for the local API's mosaic detail, which the Mosaics page itself never
/// shows and <see cref="MosaicQueries"/> therefore does not read. Port of the coordinate block of
/// <c>backend/app/services/mosaic_stats.py</c>'s <c>panel_stats</c>: a panel is where its own
/// frames point, and the target's catalogued position is the caller's fallback.
/// </summary>
/// <remarks>
/// <para>
/// The frames of a panel are the ones the membership join of spec 5.24 reaches
/// (<see cref="MosaicFrames"/>), the same frames every other mosaic figure counts, so a panel's
/// position and its integration describe one set of frames.
/// </para>
/// <para>
/// Two differences from the web source. It reads the stored <c>ra_deg</c> and <c>dec_deg</c>
/// columns (spec 5.2) where the web parses <c>OBJCTRA</c> and <c>OBJCTDEC</c> out of the raw
/// headers, and it takes the median over every counted frame where the web samples fifty. The
/// median itself is the web's: the upper middle of the sorted values, each axis on its own, so
/// the answer is always a value some frame carried and a panel straddling RA 0 is never averaged
/// into the far side of the sky.
/// </para>
/// </remarks>
public sealed class MosaicPointingQuery(DatabaseConnectionString connectionString)
{
    /// <summary>Never null. A mosaic that does not exist, or has no panel rows, answers two empty
    /// maps.</summary>
    public MosaicPointing Get(Guid mosaicId)
    {
        using var context = new GalactiLogContext(GalactiLogContextOptions.Create(connectionString.Value));

        var rowTargets = (from session in context.MosaicPanelSessions
                          join panel in context.MosaicPanels on session.PanelId equals panel.Id
                          where panel.MosaicId == mosaicId
                          select session.TargetId)
                         .Distinct()
                         .ToList();
        if (rowTargets.Count == 0)
        {
            return new MosaicPointing(new Dictionary<Guid, SkyPoint>(), new Dictionary<Guid, SkyPoint>());
        }

        var targets = context.Targets
            .Where(target => rowTargets.Contains(target.Id))
            .Select(target => new { target.Id, target.Ra, target.Dec })
            .AsEnumerable()
            .ToDictionary(target => target.Id, target => new SkyPoint(target.Ra, target.Dec));

        var included = MosaicFrames.IncludedTriples(context, mosaicId);
        var includedTargets = included.Keys.Select(key => key.TargetId).Distinct().ToList();
        var byPanel = new Dictionary<Guid, (List<double> Ra, List<double> Dec)>();
        if (includedTargets.Count > 0)
        {
            var frames = context.Images
                .Where(image => image.ImageType == "LIGHT"
                    && image.ResolvedTargetId != null
                    && image.SessionDate != null
                    && image.RaDeg != null
                    && image.DecDeg != null
                    && includedTargets.Contains(image.ResolvedTargetId.Value))
                .Select(image => new { image.ResolvedTargetId, image.SessionDate, image.PanelLabel, image.RaDeg, image.DecDeg });

            foreach (var frame in frames)
            {
                var key = TripleKey.Of(frame.ResolvedTargetId!.Value, frame.SessionDate!.Value, frame.PanelLabel);
                if (!included.TryGetValue(key, out var panel))
                {
                    continue;
                }

                if (!byPanel.TryGetValue(panel.Id, out var values))
                {
                    values = ([], []);
                    byPanel[panel.Id] = values;
                }

                values.Ra.Add(frame.RaDeg!.Value);
                values.Dec.Add(frame.DecDeg!.Value);
            }
        }

        return new MosaicPointing(
            byPanel.ToDictionary(entry => entry.Key, entry => new SkyPoint(UpperMedian(entry.Value.Ra), UpperMedian(entry.Value.Dec))),
            targets);
    }

    // mosaic_stats.py's `ras[len(ras) // 2]`: a value a frame carried, never a mean of two.
    private static double UpperMedian(List<double> values)
    {
        values.Sort();
        return values[values.Count / 2];
    }
}
