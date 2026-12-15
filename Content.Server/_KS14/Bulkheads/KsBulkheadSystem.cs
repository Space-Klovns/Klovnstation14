using Content.Shared._KS14.Bulkheads;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Bulkheads;

public sealed partial class KsBulkheadSystem : EntitySystem
{
    [Dependency] private SharedDoorSystem _doors = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedPowerReceiverSystem _power = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;

    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(0.25);
    private static readonly Vector2i[] NeighborOffsets = [new(0, 1), new(1, 0), new(0, -1), new(-1, 0)];
    private TimeSpan _nextRefresh;

    public override void Initialize()
    {
        base.Initialize();
        Subs.BuiEvents<KsBulkheadConsoleComponent>(KsBulkheadUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnConsoleOpened);
            subs.Event<KsBulkheadToggleMessage>(OnConsoleToggle);
        });
    }

    private void OnConsoleOpened(Entity<KsBulkheadConsoleComponent> ent, ref BoundUIOpenedEvent args)
    {
        _ui.SetUiState(ent.Owner, KsBulkheadUiKey.Key, GetMapState(Transform(ent).GridUid));
    }

    private void OnConsoleToggle(Entity<KsBulkheadConsoleComponent> ent, ref KsBulkheadToggleMessage args)
    {
        var transform = Transform(ent);
        if (transform.Anchored && _power.IsPowered(ent.Owner) && transform.GridUid is { } grid
            && TryGetEntity(args.Target, out var target) && HasComp<KsBulkheadComponent>(target)
            && Transform(target.Value).GridUid == grid)
        {
            CommandGroup(target.Value, open: null);
        }

        // Acknowledge the input with the resulting state, including rejected commands.
        _ui.SetUiState(ent.Owner, KsBulkheadUiKey.Key, GetMapState(transform.GridUid));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_timing.CurTime < _nextRefresh)
            return;

        _nextRefresh = _timing.CurTime + RefreshInterval;

        var states = new Dictionary<EntityUid, KsBulkheadUiState>();
        var consoles = EntityQueryEnumerator<KsBulkheadConsoleComponent, TransformComponent>();
        while (consoles.MoveNext(out var uid, out _, out var transform))
        {
            if (transform.GridUid is not { } grid || !_ui.IsUiOpen(uid, KsBulkheadUiKey.Key))
                continue;

            if (!states.TryGetValue(grid, out var state))
            {
                state = GetMapState(grid);
                states.Add(grid, state);
            }

            _ui.SetUiState(uid, KsBulkheadUiKey.Key, state);
        }
    }

    public void CommandGroup(EntityUid target, bool? open)
    {
        if (!TryComp<KsBulkheadComponent>(target, out _) || TerminatingOrDeleted(target)
            || !TryComp<DoorComponent>(target, out _) || Transform(target) is not { Anchored: true, GridUid: { } gridUid } transform
            || !TryComp<MapGridComponent>(gridUid, out var grid))
        {
            return;
        }

        var group = GetGroup(gridUid, grid, _map.TileIndicesFor(gridUid, grid, transform.Coordinates), []);
        // Starting another transition mid-stroke would reuse the previous collision and animation phase.
        if (group.Exists(door => IsMoving(door.Comp.State)))
            return;

        var shouldOpen = open ?? !group.Exists(door => door.Comp.State == DoorState.Open);
        foreach (var door in group)
        {
            if (shouldOpen && door.Comp.State is DoorState.Closed or DoorState.Denying)
                _doors.TryOpen(door, door.Comp, quiet: true);
            else if (!shouldOpen && door.Comp.State == DoorState.Open)
                _doors.TryClose(door, door.Comp);
        }
    }

    private KsBulkheadUiState GetMapState(EntityUid? gridUid)
    {
        var groups = new List<KsBulkheadGroup>();
        if (gridUid is not { } uid || !TryComp<MapGridComponent>(uid, out var grid))
            return new KsBulkheadUiState(groups);

        var visited = new HashSet<Vector2i>();
        var bulkheads = EntityQueryEnumerator<KsBulkheadComponent, TransformComponent>();
        while (bulkheads.MoveNext(out _, out _, out var transform))
        {
            if (!transform.Anchored || transform.GridUid != uid)
                continue;

            var tile = _map.TileIndicesFor(uid, grid, transform.Coordinates);
            if (visited.Contains(tile))
                continue;

            var group = GetGroup(uid, grid, tile, visited);
            if (group.Count == 0)
                continue;

            var markers = new List<KsBulkheadMarker>(group.Count);
            foreach (var door in group)
                markers.Add(new KsBulkheadMarker(GetNetEntity(door), Transform(door).LocalPosition, door.Comp.State));

            groups.Add(new KsBulkheadGroup(markers,
                group.Exists(door => IsMoving(door.Comp.State)),
                !group.Exists(door => door.Comp.State == DoorState.Open)));
        }

        return new KsBulkheadUiState(groups);
    }

    private List<Entity<DoorComponent>> GetGroup(EntityUid gridUid, MapGridComponent grid, Vector2i origin, HashSet<Vector2i> visited)
    {
        var group = new List<Entity<DoorComponent>>();
        var frontier = new Queue<Vector2i>();
        visited.Add(origin);
        frontier.Enqueue(origin);
        while (frontier.TryDequeue(out var tile))
        {
            var previousCount = group.Count;
            foreach (var uid in _map.GetAnchoredEntities(gridUid, grid, tile))
            {
                if (HasComp<KsBulkheadComponent>(uid) && !TerminatingOrDeleted(uid) && TryComp<DoorComponent>(uid, out var door))
                    group.Add((uid, door));
            }

            if (group.Count == previousCount)
                continue;

            foreach (var offset in NeighborOffsets)
            {
                var neighbor = tile + offset;
                if (visited.Add(neighbor))
                    frontier.Enqueue(neighbor);
            }
        }

        return group;
    }

    private static bool IsMoving(DoorState state) => state is DoorState.Opening or DoorState.Closing or DoorState.Emagging;
}
