using Content.Server.NPC;
using Content.Server.NPC.Queries.Considerations;
using Content.Shared.Weapons.Ranged.Events;

namespace Content.Server._KS14.NPC.Queries.Considerations;

/// <summary>
///     How full the target is of ammunition, from 0 empty to 1 full, for anything that answers
///         <see cref="GetAmmoCountEvent"/>. 0 for anything that doesn't.
/// </summary>
public sealed partial class KsTargetAmmoFullnessCon : UtilityConsideration
{
    public override float GetScore(NPCBlackboard blackboard, EntityUid ownerUid, EntityUid targetUid)
    {
        var ammoCountEvent = new GetAmmoCountEvent();
        EntityManager.EventBus.RaiseLocalEvent(targetUid, ref ammoCountEvent);

        return ammoCountEvent.Capacity <= 0
            ? 0f
            : Math.Clamp((float)ammoCountEvent.Count / ammoCountEvent.Capacity, 0f, 1f);
    }
}
