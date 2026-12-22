using Content.Server._KS14.NPC.Utility;
using Content.Server.NPC;
using Content.Server.NPC.Systems;
using Content.Server._KS14.Flood.Carrier;
using Content.Server._KS14.Flood.Forms;
using Content.Shared.ActionBlocker;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared._KS14.Flood.Carrier;
using Content.Shared._KS14.Flood.Forms;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Npc.Abilities;

/// <summary>
/// Has autonomous carriers rupture once their target is in reach.
/// </summary>
public sealed partial class KsFloodAutoRuptureSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private KsFloodCarrierSystem _carrierSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NPCSystem _npcSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private EntityQuery<KsFloodFormComponent> _formQuery = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);

    private TimeSpan _nextUpdate;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!NpcThrottle.TryConsume(ref _nextUpdate, _gameTiming.CurTime, UpdateInterval))
            return;
        var query = EntityQueryEnumerator<KsFloodAutoRuptureComponent, KsFloodCarrierComponent>();
        while (query.MoveNext(out var uid, out var autoRuptureComponent, out var carrierComponent))
        {
            if (_formSystem.IsActive(uid) && _formSystem.IsAutonomous(uid) &&
                IsTargetInReach((uid, autoRuptureComponent)) && _actionBlockerSystem.CanInteract(uid, null))
                _carrierSystem.Rupture((uid, carrierComponent));
        }
    }

    private bool IsTargetInReach(Entity<KsFloodAutoRuptureComponent> entity)
    {
        return _npcSystem.TryGetNpc(entity, out var npcComponent) &&
               npcComponent.Blackboard.TryGetValue<EntityUid>(entity.Comp.TargetKey, out var targetUid, EntityManager) &&
               !TerminatingOrDeleted(targetUid) && !_formQuery.HasComp(targetUid) &&
               _mobStateSystem.IsAlive(targetUid) &&
               _interactionSystem.InRangeUnobstructed(entity.Owner, targetUid, entity.Comp.AutoRuptureRange);
    }
}
