using Content.Server.Destructible;
using Content.Server.NPC;
using Content.Server.NPC.Queries.Considerations;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;

namespace Content.Server._KS14.NPC.Queries.Considerations;

/// <summary>
///     <see cref="TargetHealthCon"/>, for things that are not mobs too: from 1 unhurt to 0 at <see cref="TargetState"/>
///         for a mob, and to 0 at the damage that destroys anything else (<c>Destructible</c>), a vehicle or a turret.
///         <see cref="TargetHealthCon"/> scores those 0, which its curve turns into about a fifth of an unhurt mob: so a
///         fresh hull ranked below any mob for health alone.
/// </summary>
public sealed partial class KsTargetHealthCon : UtilityConsideration
{
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private DestructibleSystem _destructibleSystem = default!;
    [Dependency] private MobThresholdSystem _mobThresholdSystem = default!;

    [Dependency] private EntityQuery<DamageableComponent> _damageableQuery = default!;
    [Dependency] private EntityQuery<MobThresholdsComponent> _mobThresholdsQuery = default!;

    /// <summary>
    ///     For a mob, the state it scores 0 at; by default the first that puts it out of the fight.
    /// </summary>
    [DataField]
    public MobState TargetState = MobState.Invalid;

    public override float GetScore(NPCBlackboard blackboard, EntityUid ownerUid, EntityUid targetUid)
    {
        if (!_damageableQuery.TryComp(targetUid, out var damageableComponent))
            return 0f;

        var totalDamage = _damageableSystem.GetTotalDamage((targetUid, damageableComponent));
        if (_mobThresholdsQuery.TryComp(targetUid, out var thresholdsComponent))
        {
            if (TargetState != MobState.Invalid &&
                _mobThresholdSystem.TryGetPercentageForState(targetUid, TargetState, totalDamage, out var percentage, thresholdsComponent))
                return Math.Clamp((float) (1 - percentage), 0f, 1f);

            if (_mobThresholdSystem.TryGetIncapPercentage(targetUid, totalDamage, out var incapPercentage, thresholdsComponent))
                return Math.Clamp((float) (1 - incapPercentage), 0f, 1f);

            return 0f;
        }

        if (!_destructibleSystem.TryGetDestroyedAt(targetUid, out var destroyedAt) ||
            destroyedAt.Value <= FixedPoint2.Zero ||
            destroyedAt.Value == FixedPoint2.MaxValue)
            return 0f;

        return Math.Clamp(1f - (float) totalDamage / (float) destroyedAt.Value, 0f, 1f);
    }
}
