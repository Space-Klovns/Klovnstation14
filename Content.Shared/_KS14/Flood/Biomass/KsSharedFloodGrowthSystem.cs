using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Ghost;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Answers how long a growth takes to its next carrier, and who may know.
/// </summary>
public abstract partial class KsSharedFloodGrowthSystem : EntitySystem
{
    [Dependency] protected IGameTiming GameTiming = default!;
    [Dependency] protected EntityQuery<KsFloodFormComponent> FormQuery = default!;
    [Dependency] private EntityQuery<GhostComponent> _ghostQuery = default!;

    /// <summary>
    /// Whether someone sees the countdown: the Flood and ghosts do.
    /// </summary>
    public bool CanSeeTimer(EntityUid viewerUid)
        => FormQuery.HasComp(viewerUid) || _ghostQuery.HasComp(viewerUid);

    /// <summary>
    /// The whole seconds left until the next carrier.
    /// </summary>
    public int GetSecondsLeft(Entity<KsFloodGrowthComponent> entity)
        => Math.Max(0, (int)Math.Ceiling((entity.Comp.NextSpawn - GameTiming.CurTime).TotalSeconds));
}
