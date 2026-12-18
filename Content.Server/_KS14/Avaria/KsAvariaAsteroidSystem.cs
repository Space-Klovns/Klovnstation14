using System.Numerics;
using Content.Server.Destructible;
using Content.Server.GameTicking.Rules;
using Content.Server.RoundEnd;
using Content.Server.Station.Systems;
using Content.Shared.GameTicking.Components;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Station.Components;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Avaria;

public enum KsAvariaImpactDirection : byte
{
    West,
    East,
    South,
    North,
}

/// <summary>Configuration and runtime state of the advancing asteroid destruction front.</summary>
[RegisterComponent, Access(typeof(KsAvariaAsteroidSystem))]
public sealed partial class KsAvariaAsteroidComponent : Component
{
    [DataField] public KsAvariaImpactDirection? ForcedDirection;
    [DataField] public float SweepDuration = 1800f;
    [DataField] public float BurstInterval = 20f;
    [DataField] public float Jaggedness = 3f;
    [DataField] public float EvacuationCallDelay = 1200f;
    [DataField] public float EvacuationTravelTime = 300f;

    [ViewVariables(VVAccess.ReadOnly)] public KsAvariaImpactDirection Direction;
    [ViewVariables(VVAccess.ReadOnly)] public EntityUid? Station;
    [ViewVariables(VVAccess.ReadOnly)] public EntityUid? ReferenceGrid;
    [ViewVariables(VVAccess.ReadOnly)] public float Elapsed;
    [ViewVariables(VVAccess.ReadOnly)] public float Front;
    [ViewVariables(VVAccess.ReadOnly)] public bool Finished;

    public Matrix3x2 InitialInverse;
    public Matrix3x2 InitialWorld;
    public Angle InitialRotation;
    public MapId Map;
    public float Start;
    public float End;
    public float NextBurst;
    public int CrossMinimum;
    public int CrossMaximum;
    public bool EvacuationCalled;
    public readonly Dictionary<int, float> EdgeOffsets = new();
    public readonly Dictionary<int, EntityUid> Visuals = new();
}

/// <summary>
/// Advances a persistent jagged front across the ship, tearing out floor and anchored structures in bursts.
/// Living entities are left in the resulting space rather than deleted by the front.
/// </summary>
public sealed partial class KsAvariaAsteroidSystem : GameRuleSystem<KsAvariaAsteroidComponent>
{
    private static readonly EntProtoId FrontVisual = "KsAvariaAsteroidFrontEffect";
    [Dependency] private StationSystem _station = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private DestructibleSystem _destructible = default!;
    [Dependency] private KsAvariaEvacuationSystem _evacuation = default!;
    [Dependency] private RoundEndSystem _roundEnd = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<KsAvariaAsteroidComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<KsAvariaAsteroidComponent, KsAvariaThreatSelectedEvent>(OnSelected);
        SubscribeLocalEvent<KsAvariaAsteroidComponent, KsAvariaThreatAnnouncedEvent>(OnAnnounced);
    }

    private void OnSelected(Entity<KsAvariaAsteroidComponent> entity, ref KsAvariaThreatSelectedEvent args)
    {
        PrepareEvacuation(entity);
    }

    private void OnAnnounced(Entity<KsAvariaAsteroidComponent> entity, ref KsAvariaThreatAnnouncedEvent args)
    {
        if (entity.Comp.Station == null)
            PrepareEvacuation(entity);
    }

    private void PrepareEvacuation(Entity<KsAvariaAsteroidComponent> entity)
    {
        if (TryGetRandomStation(out var station) && _station.GetLargestGrid(station.Value) is { } grid)
        {
            entity.Comp.Station = station;
            _evacuation.SetAsteroidDestination(station.Value, grid, entity.Comp.Direction);
        }
    }

    protected override void Added(EntityUid uid, KsAvariaAsteroidComponent component, GameRuleComponent gameRule, GameRuleAddedEvent args)
    {
        base.Added(uid, component, gameRule, args);
        component.Direction = component.ForcedDirection ?? (KsAvariaImpactDirection) RobustRandom.Next(4);
        if (TryComp<KsAvariaThreatComponent>(uid, out var threat))
        {
            threat.Announcement = component.Direction switch
            {
                KsAvariaImpactDirection.West => "ks-avaria-asteroid-warning-west",
                KsAvariaImpactDirection.East => "ks-avaria-asteroid-warning-east",
                KsAvariaImpactDirection.South => "ks-avaria-asteroid-warning-south",
                _ => "ks-avaria-asteroid-warning-north",
            };
        }
    }

    protected override void Started(EntityUid uid, KsAvariaAsteroidComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);
        var station = component.Station;
        if ((station == null && !TryGetRandomStation(out station)) || _station.GetLargestGrid(station!.Value) is not { } gridUid ||
            !TryComp<MapGridComponent>(gridUid, out var grid))
        {
            Log.Error("The asteroid disaster could not find a station grid.");
            ForceEndSelf(uid, gameRule);
            return;
        }

        component.Station = station;
        component.ReferenceGrid = gridUid;
        _evacuation.SetAsteroidDestination(station.Value, gridUid, component.Direction);
        component.Map = Transform(gridUid).MapID;
        component.InitialInverse = _transform.GetInvWorldMatrix(gridUid);
        component.InitialWorld = _transform.GetWorldMatrix(gridUid);
        component.InitialRotation = _transform.GetWorldRotation(gridUid);
        var bounds = grid.LocalAABB;
        var (minimum, maximum) = component.Direction switch
        {
            KsAvariaImpactDirection.West => (bounds.Left, bounds.Right),
            KsAvariaImpactDirection.East => (-bounds.Right, -bounds.Left),
            KsAvariaImpactDirection.South => (bounds.Bottom, bounds.Top),
            _ => (-bounds.Top, -bounds.Bottom),
        };
        var jaggedness = Math.Max(0f, component.Jaggedness);
        component.Start = minimum - jaggedness;
        component.End = maximum + jaggedness;
        component.Front = component.Start;
        component.Elapsed = 0f;
        component.NextBurst = Math.Max(0.1f, component.BurstInterval);
        component.Finished = false;
        component.EvacuationCalled = false;
        component.EdgeOffsets.Clear();
        var (crossMinimum, crossMaximum) = component.Direction is KsAvariaImpactDirection.West or KsAvariaImpactDirection.East
            ? (bounds.Bottom, bounds.Top)
            : (bounds.Left, bounds.Right);
        component.CrossMinimum = (int) MathF.Floor(crossMinimum);
        component.CrossMaximum = (int) MathF.Ceiling(crossMaximum);
        UpdateVisuals(component);
    }

    protected override void ActiveTick(EntityUid uid, KsAvariaAsteroidComponent component, GameRuleComponent gameRule, float frameTime)
    {
        base.ActiveTick(uid, component, gameRule, frameTime);
        if (component.Finished || component.Station is not { } station || !TryComp<StationDataComponent>(station, out var stationData))
            return;

        component.Elapsed += frameTime;
        if (!component.EvacuationCalled && component.Elapsed >= Math.Max(0f, component.EvacuationCallDelay))
        {
            component.EvacuationCalled = true;
            _roundEnd.RequestRoundEnd(TimeSpan.FromSeconds(Math.Max(0f, component.EvacuationTravelTime)), checkCooldown: false, cantRecall: true);
        }
        if (component.Elapsed < component.NextBurst)
            return;

        component.NextBurst = component.Elapsed + Math.Max(0.1f, component.BurstInterval);
        var progress = Math.Clamp(component.Elapsed / Math.Max(0.1f, component.SweepDuration), 0f, 1f);
        component.Front = component.Start + (component.End - component.Start) * progress;
        Sweep(component, stationData);
        UpdateVisuals(component);
        component.Finished = progress >= 1f;
    }

    protected override void Ended(EntityUid uid, KsAvariaAsteroidComponent component, GameRuleComponent gameRule, GameRuleEndedEvent args)
    {
        base.Ended(uid, component, gameRule, args);
        ClearVisuals(component);
    }

    private void OnShutdown(Entity<KsAvariaAsteroidComponent> entity, ref ComponentShutdown args)
    {
        ClearVisuals(entity.Comp);
    }

    private void ClearVisuals(KsAvariaAsteroidComponent component)
    {
        foreach (var visual in component.Visuals.Values)
            if (!TerminatingOrDeleted(visual))
                QueueDel(visual);
        component.Visuals.Clear();
    }

    private float EdgeOffset(KsAvariaAsteroidComponent component, int band)
    {
        if (component.EdgeOffsets.TryGetValue(band, out var offset))
            return offset;
        var jaggedness = Math.Max(0f, component.Jaggedness);
        var previous = component.EdgeOffsets.GetValueOrDefault(band - 1);
        var step = Math.Min(1f, jaggedness);
        offset = Math.Clamp(previous + RobustRandom.NextFloat(-step, step), -jaggedness, jaggedness);
        component.EdgeOffsets.Add(band, offset);
        return offset;
    }

    private void UpdateVisuals(KsAvariaAsteroidComponent component)
    {
        if (!_map.TryGetMap(component.Map, out var mapUid))
            return;

        for (var band = component.CrossMinimum; band < component.CrossMaximum; band++)
        {
            var along = component.Front + EdgeOffset(component, band);
            var across = band + 0.5f;
            var original = component.Direction switch
            {
                KsAvariaImpactDirection.West => new Vector2(along, across),
                KsAvariaImpactDirection.East => new Vector2(-along, across),
                KsAvariaImpactDirection.South => new Vector2(across, along),
                _ => new Vector2(across, -along),
            };
            var coordinates = new EntityCoordinates(mapUid.Value, Vector2.Transform(original, component.InitialWorld));
            if (component.Visuals.TryGetValue(band, out var visual) && !TerminatingOrDeleted(visual))
                _transform.SetCoordinates(visual, coordinates);
            else
            {
                visual = Spawn(FrontVisual, coordinates);
                _transform.SetLocalRotation(visual, component.InitialRotation);
                component.Visuals[band] = visual;
            }
        }
    }

    private void Sweep(KsAvariaAsteroidComponent component, StationDataComponent station)
    {
        // A tile change may split a grid and alter station membership. Snapshot the grids before changing any tiles.
        var grids = new List<EntityUid>(station.Grids);
        foreach (var gridUid in grids)
        {
            if (!TryComp<MapGridComponent>(gridUid, out var grid) || Transform(gridUid).MapID != component.Map)
                continue;

            var world = _transform.GetWorldMatrix(gridUid);
            var removedTiles = new List<(Vector2i, Tile)>();
            var structures = new HashSet<EntityUid>();
            foreach (var tile in _map.GetAllTiles(gridUid, grid))
            {
                var local = new Vector2(tile.GridIndices.X + 0.5f, tile.GridIndices.Y + 0.5f);
                var original = Vector2.Transform(Vector2.Transform(local, world), component.InitialInverse);
                var (along, across) = component.Direction switch
                {
                    KsAvariaImpactDirection.West => (original.X, original.Y),
                    KsAvariaImpactDirection.East => (-original.X, original.Y),
                    KsAvariaImpactDirection.South => (original.Y, original.X),
                    _ => (-original.Y, original.X),
                };
                var band = (int) MathF.Floor(across);
                var offset = EdgeOffset(component, band);
                if (along > component.Front + offset)
                    continue;

                removedTiles.Add((tile.GridIndices, Tile.Empty));
                var anchored = _map.GetAnchoredEntitiesEnumerator(gridUid, grid, tile.GridIndices);
                while (anchored.MoveNext(out var entity))
                {
                    if (entity is { } target && !HasComp<MobStateComponent>(target) && !HasComp<MindContainerComponent>(target))
                        structures.Add(target);
                }
            }

            foreach (var structure in structures)
            {
                if (TerminatingOrDeleted(structure) || EntityManager.IsQueuedForDeletion(structure))
                    continue;

                // A locker or machine may contain a person. Empty it before destroying its shell.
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

            if (removedTiles.Count > 0 && !TerminatingOrDeleted(gridUid))
                _map.SetTiles(gridUid, grid, removedTiles);
        }
    }
}
