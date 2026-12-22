using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Flood.Forms;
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

    /// <summary>
    /// How soon a builder that could not lay tries again.
    /// </summary>
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(0.5);

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsFloodAutoBuilderComponent>();
        while (query.MoveNext(out var uid, out var builderComponent))
        {
            if (_gameTiming.CurTime < builderComponent.NextLay)
                continue;

            builderComponent.NextLay = _gameTiming.CurTime + RetryInterval;
            if (_formSystem.IsActive(uid) && _formSystem.IsAutonomous(uid) &&
                _actionBlockerSystem.CanInteract(uid, null))
                Lay((uid, builderComponent));
        }
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsFloodAutoBuilderComponent> entity, ref MapInitEvent args)
    {
        entity.Comp.NextLay = _gameTiming.CurTime + _random.Next(entity.Comp.MinFirstLay, entity.Comp.MaxFirstLay);
    }

    private void Lay(Entity<KsFloodAutoBuilderComponent> entity)
    {
        if (!TryGetCarpetAction(entity, out var action, out var actionEvent))
            return;

        var laying = entity.Comp.CarpetLaying;
        entity.Comp.NextLay = _gameTiming.CurTime + laying.Interval;

        // Off carpet, the form starts one with its action, which costs it the cooldown.
        if (_carpetSystem.IsOnCarpet(entity))
            _carpetSystem.TryLayCarpet(entity, laying);
        else if (!_carpetSystem.HasCarpetNearby(entity, laying))
        {
            actionEvent.Target = Transform(entity).Coordinates;
            _actionsSystem.PerformAction(entity.Owner, action.Value, actionEvent, predicted: false);
        }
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
