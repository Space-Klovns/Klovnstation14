using Content.Shared._KS14.Examine;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Examine;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Answers how long a growth takes to its next carrier.
/// </summary>
public abstract partial class KsSharedFloodGrowthSystem : EntitySystem
{
    [Dependency] protected IGameTiming GameTiming = default!;
    [Dependency] protected KsSharedFloodFormSystem FormSystem = default!;

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsFloodGrowthComponent> entity, ref ExaminedEvent args)
    {
        // A predicted placement has no server deadline yet.
        if (entity.Comp.NextSpawn == TimeSpan.Zero || !FormSystem.CanSeeHiveInfo(args.Examiner))
            return;

        using (args.PushKsGroup(nameof(KsFloodGrowthComponent), KsExaminePriority.State))
        {
            args.PushMarkup(entity.Comp.Hold switch
            {
                KsFloodSpawnHold.Offspring => Loc.GetString("ks-flood-hold-offspring"),
                KsFloodSpawnHold.Population => Loc.GetString("ks-flood-hold-population"),
                KsFloodSpawnHold.Crowded => Loc.GetString("ks-flood-hold-crowded"),
                _ => Loc.GetString("ks-flood-countdown", ("seconds", GetSecondsLeft(entity))),
            });
        }
    }

    /// <summary>
    /// The whole seconds left until the next carrier.
    /// </summary>
    public int GetSecondsLeft(Entity<KsFloodGrowthComponent> entity)
        => Math.Max(0, (int)Math.Ceiling((entity.Comp.NextSpawn - GameTiming.CurTime).TotalSeconds));
}
