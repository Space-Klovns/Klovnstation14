using Robust.Shared.Timing;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Answers how long a growth takes to its next carrier.
/// </summary>
public abstract partial class KsSharedFloodGrowthSystem : EntitySystem
{
    [Dependency] protected IGameTiming GameTiming = default!;

    /// <summary>
    /// The whole seconds left until the next carrier.
    /// </summary>
    public int GetSecondsLeft(Entity<KsFloodGrowthComponent> entity)
        => Math.Max(0, (int)Math.Ceiling((entity.Comp.NextSpawn - GameTiming.CurTime).TotalSeconds));
}
