using Content.Shared._KS14.Construction;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Bed.Sleep;
using Content.Shared.Body.Systems;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.StatusEffectNew;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Content.Shared._KS14.Random.Helpers;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Klovnmed.SurgicalMovementRisk;

/// <summary>
///     Checks, every so often, whether a patient walking about mid-surgery hurts themselves: their wound bleeds more, and
///         with their ribcage open they may pass out. Predicted, but for passing out: the roll is seeded by tick and
///         entity, so the walking patient's client rolls the same as the server.
/// </summary>
public sealed partial class KsSurgicalMovementRiskSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private SharedBloodstreamSystem _bloodstreamSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private StandingStateSystem _standingStateSystem = default!;
    [Dependency] private StatusEffectsSystem _statusEffectsSystem = default!;

    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    [SubscribeLocalEvent]
    private void OnNodeChanged(Entity<KsSurgicalMovementRiskComponent> entity, ref KsConstructionNodeChangedEvent args)
    {
        entity.Comp.Node = args.NewNode is { } node && entity.Comp.Risks.ContainsKey(node.Name) ? node.Name : null;
        entity.Comp.NextCheck = _gameTiming.CurTime + entity.Comp.Interval;
        Dirty(entity);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _gameTiming.CurTime;
        var query = EntityQueryEnumerator<KsSurgicalMovementRiskComponent>();
        while (query.MoveNext(out var uid, out var riskComponent))
        {
            if (riskComponent.Node is not { } node ||
                curTime < riskComponent.NextCheck)
                continue;

            riskComponent.NextCheck = curTime + riskComponent.Interval;
            Dirty(uid, riskComponent);

            if (!IsWalking((uid, riskComponent)) ||
                !riskComponent.Risks.TryGetValue(node, out var risk))
                continue;

            var random = KsSharedRandomExtensions.RandomWithHashCodeCombinedSeed((int)_gameTiming.CurTick.Value, KsSharedRandomExtensions.GetNetId(uid, EntityManager));
            if (random.NextSingle() >= risk.Chance)
                continue;

            if (risk.Bleed > 0f)
                _bloodstreamSystem.TryModifyBleedAmount(uid, risk.Bleed);

            // Only the server puts them to sleep: sleep isn't safe to predict (its snoring is added and removed again as
            // the client re-predicts). The roll is the same on both sides, and the fall is heard by all anyway.
            if (risk.Unconscious is { } unconscious && _netManager.IsServer)
                _statusEffectsSystem.TryAddStatusEffectDuration(uid, SleepingSystem.StatusEffectForcedSleeping, unconscious);

            if (risk.Popup is { } popup)
                _popupSystem.PopupEntity(KsPopupMessage.Create(popup), uid, uid, PopupType.MediumCaution);
        }
    }

    /// <summary>
    ///     On its feet and moving, rather than lying on a table or being dragged.
    /// </summary>
    private bool IsWalking(Entity<KsSurgicalMovementRiskComponent> entity)
    {
        return !_standingStateSystem.IsDown(entity.Owner) &&
               _physicsQuery.TryComp(entity, out var physicsComponent) &&
               physicsComponent.LinearVelocity.LengthSquared() >= entity.Comp.MinSpeed * entity.Comp.MinSpeed;
    }
}
