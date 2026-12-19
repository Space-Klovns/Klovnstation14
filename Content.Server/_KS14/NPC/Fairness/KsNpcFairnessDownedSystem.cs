using Content.Shared.Mobs;

namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     Hears an NPC with <see cref="KsNpcFairnessComponent"/> go down and broadcasts <see cref="KsNpcFairnessDownedEvent"/>.
///         Only one system may subscribe to the component's <see cref="MobStateChangedEvent"/>, and several answer the
///         moment, so they all subscribe to the broadcast instead.
/// </summary>
public sealed partial class KsNpcFairnessDownedSystem : EntitySystem
{
    [SubscribeLocalEvent]
    private void OnMobStateChanged(Entity<KsNpcFairnessComponent> entity, ref MobStateChangedEvent args)
    {
        if (args.OldMobState != MobState.Alive || args.NewMobState == MobState.Alive)
            return;

        var ev = new KsNpcFairnessDownedEvent(entity.Owner);
        RaiseLocalEvent(ref ev);
    }
}
