using System.Numerics;
using Content.Server._KS14.NPC.Fairness;
using Robust.Shared.Physics.Components;

namespace Content.Server.NPC.Systems;

/// <summary>
///     Human aim mistakes for NPCs with <see cref="KsNpcFairnessComponent.Aim"/>: see <see cref="KsNpcAimSystem"/>.
/// </summary>
public sealed partial class NPCCombatSystem
{
    [Dependency] private KsNpcAimSystem _ksNpcAimSystem = default!;

    /// <summary>
    ///     Throws <paramref name="targetSpot"/> off by however far <paramref name="shooterUid"/> misses; nothing for an NPC
    ///         without aim settings. Just after the dark aim, so the fire lane check judges the shot as it will go.
    /// </summary>
    private void KsApplyAimError(EntityUid shooterUid,
        EntityUid targetUid,
        PhysicsComponent targetBody,
        float distance,
        Vector2 worldPos,
        TimeSpan nextFire,
        ref Vector2 targetSpot)
    {
        _ksNpcAimSystem.ApplyAim(shooterUid, targetUid, targetBody.LinearVelocity, distance, worldPos, nextFire, ref targetSpot);
    }
}
