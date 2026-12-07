namespace GalactiLog.Data.Queries;

/// <summary>What one rig (a canonical telescope and camera, either null where the frames record
/// none) captured on one night, over every target.</summary>
/// <param name="IntegrationSeconds">The sum of the frames' exposure times, a missing exposure
/// counting as zero, as the night's own total counts it.</param>
public sealed record NightRig(
    DateOnly Night,
    string? Telescope,
    string? Camera,
    double IntegrationSeconds,
    int FrameCount,
    IReadOnlyList<NightRigTarget> Targets);

/// <summary>One target's share of a <see cref="NightRig"/>.</summary>
/// <param name="TargetId">The resolved target, or null for frames whose <c>OBJECT</c> resolved to
/// no target; <paramref name="Name"/> is then the <c>OBJECT</c> name, or "Uncategorized".</param>
public sealed record NightRigTarget(
    Guid? TargetId,
    string Name,
    double IntegrationSeconds,
    int FrameCount);
