using System.Numerics;
using Content.Server.Destructible;
using Content.Server.GameTicking.Rules;
using Content.Server.RoundEnd;
using Content.Server.Station.Systems;
using Content.Shared.GameTicking.Components;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs;
using Content.Shared.Station.Components;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server._KS14.Avaria;

/// <summary>Configuration and state for the hostile automated defense battery.</summary>
[RegisterComponent, Access(typeof(KsAvariaAdsSystem))]
public sealed partial class KsAvariaAdsComponent : Component
{
    [DataField] public float ShotInterval = 120f;
    [DataField] public float WarningTime = 10f;
    [DataField] public float BlastRadius = 6f;
    [DataField] public float EvacuationTravelTime = 300f;
    public EntityUid? Station;
    public EntityCoordinates? Target;
    public float Elapsed;
    public float NextShot;
    public float FireAt;
    public bool Disabled;
}

public sealed partial class KsAvariaAdsSystem : GameRuleSystem<KsAvariaAdsComponent>
{
    [Dependency] private StationSystem _station = default!;
    [Dependency] private KsAvariaRelaySystem _relays = default!;
    [Dependency] private KsAvariaEvacuationSystem _evacuation = default!;
    [Dependency] private KsAvariaAnnouncementSystem _announcements = default!;
    [Dependency] private KsAvariaDirectorSystem _director = default!;
    [Dependency] private RoundEndSystem _roundEnd = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private DestructibleSystem _destructible = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<KsAvariaAdsComponent, KsAvariaThreatSelectedEvent>(OnSelected);
        SubscribeLocalEvent<KsAvariaAdsComponent, KsAvariaThreatAnnouncedEvent>(OnAnnounced);
        SubscribeLocalEvent<KsAvariaAdsComponent, KsAvariaRelayObjectiveCompletedEvent>(OnCompleted);
        SubscribeLocalEvent<KsAvariaAdsComponent, KsAvariaRelayObjectiveFailedEvent>(OnFailed);
    }

    private void OnSelected(Entity<KsAvariaAdsComponent> entity, ref KsAvariaThreatSelectedEvent args)
    {
        if (!TryGetRandomStation(out var station))
            return;
        entity.Comp.Station = station;
        _evacuation.SetNearbyDestination(station.Value);
    }

    private void OnAnnounced(Entity<KsAvariaAdsComponent> entity, ref KsAvariaThreatAnnouncedEvent args)
    {
        var station = entity.Comp.Station;
        if ((station == null && !TryGetRandomStation(out station)) || !TryComp<KsAvariaRelayNetworkComponent>(entity, out var network))
            return;
        entity.Comp.Station = station;
        _evacuation.SetNearbyDestination(station!.Value);
        var candidates = new List<EntityUid>();
        var query = EntityQueryEnumerator<KsAvariaRelayComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out _))
            if (_station.GetOwningStation(uid) == station)
                candidates.Add(uid);
        _relays.StartNetwork((entity.Owner, network), candidates);
    }

    private void OnCompleted(Entity<KsAvariaAdsComponent> entity, ref KsAvariaRelayObjectiveCompletedEvent args)
    {
        entity.Comp.Disabled = true;
        _announcements.Announce("ks-avaria-ads-uplink-complete", Filter.Empty().AddWhere(GameTicker.UserHasJoinedGame));
        var query = EntityQueryEnumerator<KsAvariaDirectorComponent>();
        while (query.MoveNext(out var uid, out var director))
            if (director.SelectedThreat == entity.Owner)
                _director.TrySetOutcome((uid, director), KsAvariaCrewOutcome.Succeeded);
        _roundEnd.EndRound();
    }

    private void OnFailed(Entity<KsAvariaAdsComponent> entity, ref KsAvariaRelayObjectiveFailedEvent args)
    {
        _announcements.Announce("ks-avaria-ads-relays-lost", Filter.Empty().AddWhere(GameTicker.UserHasJoinedGame));
        _roundEnd.RequestRoundEnd(TimeSpan.FromSeconds(Math.Max(0f, entity.Comp.EvacuationTravelTime)), checkCooldown: false, cantRecall: true);
    }

    protected override void Started(EntityUid uid, KsAvariaAdsComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);
        component.Elapsed = 0f;
        component.NextShot = Math.Max(0f, component.ShotInterval);
    }

    protected override void ActiveTick(EntityUid uid, KsAvariaAdsComponent component, GameRuleComponent gameRule, float frameTime)
    {
        base.ActiveTick(uid, component, gameRule, frameTime);
        if (component.Disabled || component.Station is not { } station)
            return;
        component.Elapsed += frameTime;
        if (component.Target is { } target && component.Elapsed >= component.FireAt)
        {
            component.Target = null;
            Strike(target, component.BlastRadius, station);
            component.NextShot = component.Elapsed + Math.Max(1f, component.ShotInterval);
        }
        if (component.Target != null || component.Elapsed < component.NextShot)
            return;
        var targets = new List<EntityCoordinates>();
        var query = EntityQueryEnumerator<ActorComponent, MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var mob, out _, out var state, out var transform))
            if (state.CurrentState != MobState.Dead && transform.GridUid != null && _station.GetOwningStation(mob) == station)
                targets.Add(transform.Coordinates);
        if (targets.Count == 0)
        {
            component.NextShot = component.Elapsed + 10f;
            return;
        }
        component.Target = RobustRandom.Pick(targets);
        component.FireAt = component.Elapsed + Math.Max(0f, component.WarningTime);
        _announcements.Announce("ks-avaria-ads-shot-warning", Filter.Empty().AddWhere(GameTicker.UserHasJoinedGame));
    }

    public void Strike(EntityCoordinates target, float radius, EntityUid station)
    {
        if (!TryComp<StationDataComponent>(station, out var data) || TerminatingOrDeleted(target.EntityId))
            return;
        var targetWorld = EntityManager.System<SharedTransformSystem>().ToMapCoordinates(target);
        Spawn("KsAvariaAdsImpactEffect", targetWorld);
        var transforms = EntityManager.System<SharedTransformSystem>();
        foreach (var gridUid in new List<EntityUid>(data.Grids))
        {
            if (!TryComp<MapGridComponent>(gridUid, out var grid) || Transform(gridUid).MapID != targetWorld.MapId)
                continue;
            var inverse = transforms.GetInvWorldMatrix(gridUid);
            var localTarget = Vector2.Transform(targetWorld.Position, inverse);
            var tiles = new List<(Vector2i, Tile)>();
            var structures = new HashSet<EntityUid>();
            foreach (var tile in _map.GetAllTiles(gridUid, grid))
            {
                var center = new Vector2(tile.GridIndices.X + 0.5f, tile.GridIndices.Y + 0.5f);
                if (Vector2.DistanceSquared(center, localTarget) > radius * radius)
                    continue;
                tiles.Add((tile.GridIndices, Tile.Empty));
                var anchored = _map.GetAnchoredEntitiesEnumerator(gridUid, grid, tile.GridIndices);
                while (anchored.MoveNext(out var candidate))
                    if (candidate is { } structure && !HasComp<MobStateComponent>(structure) && !HasComp<MindContainerComponent>(structure))
                        structures.Add(structure);
            }
            foreach (var structure in structures)
            {
                if (TerminatingOrDeleted(structure) || EntityManager.IsQueuedForDeletion(structure))
                    continue;
                if (TryComp<ContainerManagerComponent>(structure, out var manager))
                {
                    var containers = new List<BaseContainer>();
                    foreach (var container in _containers.GetAllContainers(structure, manager))
                        containers.Add(container);
                    foreach (var container in containers)
                        _containers.EmptyContainer(container, force: true);
                }
                _destructible.DestroyEntity(structure);
            }
            if (tiles.Count > 0 && !TerminatingOrDeleted(gridUid))
                _map.SetTiles(gridUid, grid, tiles);
        }
    }
}
