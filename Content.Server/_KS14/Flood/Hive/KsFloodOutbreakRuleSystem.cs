using Content.Server.StationEvents.Events;
using Content.Shared.GameTicking.Components;
using Content.Shared.Station.Components;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Hive;

/// <inheritdoc cref="KsFloodOutbreakRuleComponent"/>
public sealed partial class KsFloodOutbreakRuleSystem : StationEventSystem<KsFloodOutbreakRuleComponent>
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsFloodSpawnSiteSystem _spawnSiteSystem = default!;

    protected override void Started(EntityUid uid, KsFloodOutbreakRuleComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);

        if (!TryGetRandomStation(out var station) || !TryComp<StationDataComponent>(station, out var stationDataComponent))
            return;

        component.PendingGrid = StationSystem.GetLargestGrid((station.Value, stationDataComponent));
        TryPlace((uid, component));
    }

    protected override void ActiveTick(EntityUid uid, KsFloodOutbreakRuleComponent component, GameRuleComponent gameRule, float frameTime)
    {
        base.ActiveTick(uid, component, gameRule, frameTime);

        if (component.PendingGrid != null && _gameTiming.CurTime >= component.NextAttempt)
            TryPlace((uid, component));
    }

    protected override void Ended(EntityUid uid, KsFloodOutbreakRuleComponent component, GameRuleComponent gameRule, GameRuleEndedEvent args)
    {
        base.Ended(uid, component, gameRule, args);

        if (component.PendingGrid != null)
            Log.Warning($"{ToPrettyString(uid)} found nowhere to begin an outbreak.");
    }

    private void TryPlace(Entity<KsFloodOutbreakRuleComponent> entity)
    {
        if (!TryComp<MapGridComponent>(entity.Comp.PendingGrid, out var gridComponent) ||
            !ProtoMan.Index<Robust.Shared.Prototypes.EntityPrototype>(entity.Comp.Spawner)
                .TryComp<KsFloodScoutRoleComponent>(out var roleComponent, Factory))
            return;

        var settings = roleComponent.Site;
        if (!_spawnSiteSystem.TryPick((entity.Comp.PendingGrid.Value, gridComponent), settings, out var pick))
        {
            entity.Comp.NextAttempt = _gameTiming.CurTime + roleComponent.RetryInterval;
            return;
        }

        var spawnerUid = SpawnAtPosition(entity.Comp.Spawner, pick.Coordinates);
        Comp<KsFloodScoutRoleComponent>(spawnerUid).Relocatable = true;
        entity.Comp.PendingGrid = null;
    }
}
