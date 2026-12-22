using Content.Shared._KS14.Flood;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Npc;

/// <summary>
/// Uses the production actions of autonomous forms.
/// </summary>
public sealed partial class KsFloodAbilityUseSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private KsFloodSystem _floodSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SharedActionsSystem _actionsSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);

    private TimeSpan _nextUpdate;

    // Producing a constructor adds the very component being enumerated, so work from a snapshot.
    private readonly List<Entity<KsFloodAbilityUserComponent>> _due = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = _gameTiming.CurTime + UpdateInterval;
        _due.Clear();
        var query = EntityQueryEnumerator<KsFloodAbilityUserComponent>();
        while (query.MoveNext(out var uid, out var abilityUserComponent))
        {
            if (_gameTiming.CurTime >= abilityUserComponent.NextUse)
                _due.Add((uid, abilityUserComponent));
        }

        foreach (var entity in _due)
        {
            if (EntityManager.IsQueuedForDeletion(entity) || !_mobStateSystem.IsAlive(entity) ||
                _containerSystem.IsEntityOrParentInContainer(entity.Owner))
                continue;

            entity.Comp.NextUse = _gameTiming.CurTime + entity.Comp.UseInterval;
            if (_floodSystem.IsAutonomous(entity))
                UseAbilities(entity);

            entity.Comp.ProductionStarted = true;
        }
    }

    private void UseAbilities(Entity<KsFloodAbilityUserComponent> entity)
    {
        var canAct = _actionBlockerSystem.CanInteract(entity, null);
        foreach (var action in _actionsSystem.GetActions(entity))
        {
            if (!_actionsSystem.ValidAction(action) ||
                _actionsSystem.GetEvent(action.Owner) is not KsFloodActionEvent actionEvent ||
                actionEvent.Ability is not (FloodAbility.Infectors or FloodAbility.Builders))
                continue;

            if (actionEvent.Ability == FloodAbility.Builders && !NeedsBuilder(entity))
                continue;

            // A fresh AI waits one production cycle. Ghosts taking over the same body inherit the remaining
            // delay on the granted action.
            if (actionEvent.Ability == FloodAbility.Infectors && !entity.Comp.ProductionStarted)
                _actionsSystem.StartUseDelay((action, action));
            else if (canAct)
                _actionsSystem.PerformAction(entity.Owner, action, actionEvent, predicted: false);
        }
    }

    private bool NeedsBuilder(Entity<KsFloodAbilityUserComponent> entity)
    {
        var count = 0;
        foreach (var otherUid in _entityLookupSystem.GetEntitiesInRange(Transform(entity).Coordinates, entity.Comp.BuilderRange))
        {
            if (TryComp<KsFloodFormComponent>(otherUid, out var formComponent) && formComponent.Form == FloodForm.Constructor &&
                _mobStateSystem.IsAlive(otherUid) && ++count >= entity.Comp.NearbyBuilderLimit)
                return false;
        }

        return true;
    }
}
