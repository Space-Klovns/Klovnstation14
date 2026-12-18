using System.Linq;
using Content.Server.GameTicking;
using Content.Server.Spawners.Components;
using Content.Server.Power.Components;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Avaria;

/// <summary>Reuses Saltern's passenger and security spawn points until the hauler is mapped.</summary>
public sealed partial class KsAvariaPlaceholderMapSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private TurfSystem _turf = default!;
    private static readonly HashSet<string> RelayAnchors = new()
    {
        "ComputerAtmosMonitoring", "ComputerPowerMonitoring", "ComputerCriminalRecords",
        "ComputerCrewMonitoring", "ComputerResearchAndDevelopment", "ComputerCargoOrders", "ComputerComms",
    };
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PostGameMapLoad>(OnMapLoaded);
    }

    private void OnMapLoaded(PostGameMapLoad args)
    {
        if (args.GameMap.ID != "KsAvariaSaltern")
            return;

        var points = AllEntityQuery<SpawnPointComponent, TransformComponent>();
        while (points.MoveNext(out _, out var spawn, out var transform))
        {
            if (transform.GridUid is not { } grid || !args.Grids.Contains(grid))
                continue;

            if (spawn.Job == "Passenger")
                spawn.Job = "KsAvariaCrew";
            else if (spawn.Job == "SecurityOfficer")
                spawn.Job = "KsAvariaSecurity";
        }

        PlaceRelays(args);
    }

    private void PlaceRelays(PostGameMapLoad args)
    {
        var anchors = new List<(EntityUid Grid, EntityCoordinates Coordinates)>();
        var query = AllEntityQuery<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out _, out var metadata, out var transform))
        {
            if (metadata.EntityPrototype is not { } proto || !RelayAnchors.Contains(proto.ID) ||
                transform.GridUid is not { } grid || !args.Grids.Contains(grid))
                continue;
            anchors.Add((grid, transform.Coordinates));
        }

        var used = new HashSet<(EntityUid, Vector2i)>();
        foreach (var (gridUid, coordinates) in anchors)
        {
            if (!TryComp<MapGridComponent>(gridUid, out var grid))
                continue;
            var origin = _map.TileIndicesFor(gridUid, grid, coordinates);
            var placed = false;
            for (var distance = 1; distance <= 8 && !placed; distance++)
            for (var x = -distance; x <= distance && !placed; x++)
            for (var y = -distance; y <= distance && !placed; y++)
            {
                if (Math.Max(Math.Abs(x), Math.Abs(y)) != distance)
                    continue;
                var tile = origin + new Vector2i(x, y);
                if (used.Contains((gridUid, tile)) || !_map.TryGetTileRef(gridUid, grid, tile, out var tileRef) ||
                    tileRef.Tile.IsEmpty || _turf.IsTileBlocked(tileRef, CollisionGroup.Impassable))
                    continue;
                var cableNearby = false;
                for (var cx = -3; cx <= 3 && !cableNearby; cx++)
                for (var cy = -3; cy <= 3 && !cableNearby; cy++)
                {
                    if (cx * cx + cy * cy > 9)
                        continue;
                    var entities = _map.GetAnchoredEntitiesEnumerator(gridUid, grid, tile + new Vector2i(cx, cy));
                    while (entities.MoveNext(out var candidate))
                        if (candidate is { } uid && HasComp<ExtensionCableProviderComponent>(uid))
                        {
                            cableNearby = true;
                            break;
                        }
                }
                if (!cableNearby)
                    continue;
                Spawn("KsAvariaRelayComputer", new EntityCoordinates(gridUid, tile.X + 0.5f, tile.Y + 0.5f));
                used.Add((gridUid, tile));
                placed = true;
            }
        }
    }
}
