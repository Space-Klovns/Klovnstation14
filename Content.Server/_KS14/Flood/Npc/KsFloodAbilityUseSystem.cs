using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Forms;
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
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SharedActionsSystem _actionsSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;

    private readonly HashSet<Entity<KsFloodFormComponent>> _nearbyForms = new();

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
            if (_formSystem.IsAutonomous(entity))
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
                _actionsSystem.GetEvent(action.Owner) is not KsFloodSpawnActionEvent spawnEvent)
                continue;

            var isInfector = _hiveSystem.IsInfector(spawnEvent.Prototype);
            if (!isInfector && !NeedsBuilder(entity))
                continue;

            // A fresh AI waits one production cycle. Ghosts taking over the same body inherit the remaining
            // delay on the granted action.
            if (isInfector && !entity.Comp.ProductionStarted)
                _actionsSystem.StartUseDelay((action, action));
            else if (canAct)
                _actionsSystem.PerformAction(entity.Owner, action, spawnEvent, predicted: false);
        }
    }

    private bool NeedsBuilder(Entity<KsFloodAbilityUserComponent> entity)
    {
        var count = 0;
        _nearbyForms.Clear();
        _entityLookupSystem.GetEntitiesInRange(Transform(entity).Coordinates, entity.Comp.BuilderRange, _nearbyForms);
        foreach (var (otherUid, _) in _nearbyForms)
        {
            if (TryComp<KsFloodFormComponent>(otherUid, out var formComponent) && formComponent.Form == KsFloodFormKind.Constructor &&
                _mobStateSystem.IsAlive(otherUid) && ++count >= entity.Comp.NearbyBuilderLimit)
                return false;
        }

        return true;
    }
}
