using Content.Server.Clothing.Systems;
using Content.Shared.Damage.Systems;
using Content.Shared.Maps;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Physics;
using Content.Shared.Roles;
using Content.Shared.Station.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.ClientBench;

/// <summary>
///     Sets up the scenes of the client benchmark: a spot on the station with a crowd that wanders about on a fixed
///         schedule, so every run draws much the same thing. Does nothing until its command is used.
/// </summary>
public sealed partial class KsClientBenchSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private OutfitSystem _outfitSystem = default!;
    [Dependency] private SharedGodmodeSystem _godmodeSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedMoverController _moverController = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;

    private static readonly EntProtoId MobId = "MobHuman";

    private static readonly ProtoId<StartingGearPrototype>[] Gear =
    [
        "PassengerGear", "SecurityOfficerGear", "DoctorGear", "StationEngineerGear", "ScientistGear", "CargoTechGear",
        "ChefGear", "BotanistGear", "CaptainGear", "ParamedicGear", "AtmosphericTechnicianGear", "DetectiveGear",
    ];

    private static readonly Direction[] Directions =
        [Direction.East, Direction.North, Direction.West, Direction.South];

    /// <summary>
    ///     Clears the last scene, then puts the player and a crowd on the free tiles nearest the first station entity of
    ///         the prototype.
    /// </summary>
    public bool TrySetScene(EntityUid playerUid, EntProtoId anchorId, int mobs)
    {
        var mobQuery = EntityQueryEnumerator<KsClientBenchMobComponent>();
        while (mobQuery.MoveNext(out var uid, out _))
        {
            QueueDel(uid);
        }

        if (!TryFindAnchor(anchorId, out var gridEntity, out var anchorTile))
            return false;

        var tiles = GetFreeTiles(gridEntity, anchorTile, 1 + mobs * 2);
        if (tiles.Count == 0)
            return false;

        _godmodeSystem.EnableGodmode(playerUid);
        _transformSystem.SetCoordinates(playerUid, _mapSystem.GridTileToLocal(gridEntity, gridEntity.Comp, tiles[0]));

        for (var i = 0; i < mobs; i++)
        {
            // Every other tile while there are enough, so that they have room to walk.
            var tile = tiles[(1 + i * 2) % tiles.Count];
            var mobUid = Spawn(MobId, _mapSystem.GridTileToLocal(gridEntity, gridEntity.Comp, tile));
            _outfitSystem.SetOutfit(mobUid, Gear[i % Gear.Length]);
            _godmodeSystem.EnableGodmode(mobUid);
            AddComp<KsClientBenchMobComponent>(mobUid).Index = i;
        }

        return true;
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<KsClientBenchMobComponent, InputMoverComponent>();
        while (query.MoveNext(out var uid, out var benchMobComponent, out var moverComponent))
        {
            var step = (int)(_gameTiming.CurTime.TotalSeconds + benchMobComponent.Index * 0.25);
            // Half walk along each axis, turning back every second.
            var direction = Directions[step % 2 * 2 + benchMobComponent.Index % 2];
            if (benchMobComponent.Direction == direction)
                continue;

            if (benchMobComponent.Direction is { } oldDirection)
                _moverController.SetVelocityDirection((uid, moverComponent), oldDirection, 0, false);

            _moverController.SetVelocityDirection((uid, moverComponent), direction, 0, true);
            benchMobComponent.Direction = direction;
        }
    }

    private bool TryFindAnchor(EntProtoId anchorId, out Entity<MapGridComponent> gridEntity, out Vector2i anchorTile)
    {
        gridEntity = default;
        anchorTile = default;
        var found = false;

        var query = EntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out _, out var metaDataComponent, out var transformComponent))
        {
            if (metaDataComponent.EntityPrototype?.ID != anchorId.Id
                || transformComponent.GridUid is not { } gridUid
                || !HasComp<StationMemberComponent>(gridUid)
                || !TryComp<MapGridComponent>(gridUid, out var gridComponent))
                continue;

            // Lowest position rather than first found, so that the enumeration order doesn't matter.
            var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
            if (found && (tile.X, tile.Y).CompareTo((anchorTile.X, anchorTile.Y)) >= 0)
                continue;

            gridEntity = (gridUid, gridComponent);
            anchorTile = tile;
            found = true;
        }

        return found;
    }

    /// <summary>
    ///     The free tiles reachable from around the anchor, nearest first.
    /// </summary>
    private List<Vector2i> GetFreeTiles(Entity<MapGridComponent> gridEntity, Vector2i anchorTile, int count)
    {
        var free = new List<Vector2i>();
        var seen = new HashSet<Vector2i> { anchorTile };
        var queue = new Queue<Vector2i>();
        queue.Enqueue(anchorTile);

        while (free.Count < count && queue.TryDequeue(out var tile))
        {
            foreach (var direction in Directions)
            {
                var next = tile + direction.ToIntVec();
                if (!seen.Add(next)
                    || !_mapSystem.TryGetTileRef(gridEntity, gridEntity.Comp, next, out var tileRef)
                    || tileRef.Tile.IsEmpty
                    || _turfSystem.IsTileBlocked(tileRef, CollisionGroup.MobMask))
                    continue;

                free.Add(next);
                queue.Enqueue(next);
            }
        }

        return free;
    }
}
