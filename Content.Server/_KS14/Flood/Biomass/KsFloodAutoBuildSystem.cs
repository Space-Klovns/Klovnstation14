using Content.Server._KS14.Flood.Forms;
using System.Diagnostics.CodeAnalysis;
using Content.Server.Actions;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Lets autonomous builders lay carpet, as long as their own carpet action is ready.
/// </summary>
public sealed partial class KsFloodAutoBuildSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private ActionsSystem _actionsSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private KsFloodCarpetSystem _carpetSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);

    private TimeSpan _nextUpdate;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = _gameTiming.CurTime + UpdateInterval;
        var query = EntityQueryEnumerator<KsFloodAutoBuilderComponent>();
        while (query.MoveNext(out var uid, out var builderComponent))
        {
            if (_gameTiming.CurTime >= builderComponent.NextSpread && _formSystem.IsActive(uid) &&
                _formSystem.IsAutonomous(uid) && _actionBlockerSystem.CanInteract(uid, null))
                Spread((uid, builderComponent));
        }
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsFloodAutoBuilderComponent> entity, ref MapInitEvent args)
    {
        entity.Comp.NextSpread = _gameTiming.CurTime +
                                 _random.Next(entity.Comp.MinFirstSpread, entity.Comp.MaxFirstSpread);
    }

    private void Spread(Entity<KsFloodAutoBuilderComponent> entity)
    {
        if (!TryGetCarpetAction(entity, out var action, out var actionEvent))
            return;

        entity.Comp.NextSpread = _gameTiming.CurTime + entity.Comp.SpreadInterval;
        if (_carpetSystem.HasCarpetNearby(entity, entity.Comp.CarpetLimit, entity.Comp.CarpetRange))
            return;

        if (_carpetSystem.IsOnCarpet(entity))
            _carpetSystem.LayCarpetAround(entity, entity.Comp.SpreadTiles);
        else
            _actionsSystem.PerformAction(entity.Owner, action.Value, actionEvent, predicted: false);
    }

    private bool TryGetCarpetAction(
        EntityUid uid,
        [NotNullWhen(true)] out Entity<ActionComponent>? carpetAction,
        [NotNullWhen(true)] out KsFloodBuildActionEvent? carpetEvent)
    {
        foreach (var action in _actionsSystem.GetActions(uid))
        {
            if (_actionsSystem.GetEvent(action.Owner) is not KsFloodBuildActionEvent actionEvent ||
                actionEvent.Prototype.Id != KsSharedFloodCarpetSystem.CarpetPrototype.Id ||
                !_actionsSystem.ValidAction(action))
                continue;

            carpetAction = action;
            carpetEvent = actionEvent;
            return true;
        }

        carpetAction = null;
        carpetEvent = null;
        return false;
    }
}
