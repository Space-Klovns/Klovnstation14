using System.Numerics;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Response;

public sealed partial class KsRaidResponseSystem
{
    /// <summary>
    ///     Turns of the first bearing tried, at <see cref="BearingTurn"/> apart, before sites may stand closer together
    ///         than <see cref="KsRaidResponseComponent.MinSeparation"/>.
    /// </summary>
    private const int BearingTurns = 8;

    private static readonly Angle BearingTurn = Angle.FromDegrees(45);

    /// <summary>
    ///     Half a tile, less a little: what stands on a tile, from its centre.
    /// </summary>
    private const float OnTileRange = 0.45f;

    private readonly HashSet<Entity<MobStateComponent>> _mobsOnTile = new();

    /// <summary>
    ///     A room a squad could come in by: where its anchor is, the tiles of its members, and where it lies from the
    ///         centre.
    /// </summary>
    private readonly record struct SiteOption(int Room, Vector2i Anchor, List<Vector2i> Tiles, Angle Bearing, float Radius);

    /// <summary>
    ///     The insertion sites the raid map's response would use if it opened now; empty without a response.
    /// </summary>
    public List<KsRaidResponseSite> PickSites(EntityUid raidMapUid)
    {
        if (!_stateQuery.TryComp(raidMapUid, out var stateComponent)
            || !_raidMapQuery.TryComp(raidMapUid, out var raidMapComponent)
            || !_responseQuery.TryComp(stateComponent.RuleUid, out var responseComponent))
            return new List<KsRaidResponseSite>();

        return PickSites((raidMapUid, stateComponent, raidMapComponent), responseComponent);
    }

    /// <summary>
    ///     Up to <see cref="KsRaidResponseComponent.SquadCount"/> sites at bearings evenly round the centre, the first
    ///         at random from the map's seed: each in an outer room, far from where contractors came in, clear of
    ///         extraction points and contractors, out of their sight, with a free tile for every member. Rules are
    ///         eased, in turn, only when a squad finds no room: the first bearing turned, then sites closer together,
    ///         then contractors nearer.
    /// </summary>
    private List<KsRaidResponseSite> PickSites(Entity<KsRaidResponseStateComponent, KsRaidMapComponent> raid, KsRaidResponseComponent responseComponent)
    {
        var best = new List<SiteOption>();
        var raidMapComponent = raid.Comp2;
        var squadSize = responseComponent.Squad.Count;
        if (responseComponent.SquadCount <= 0 || squadSize == 0 || !_gridQuery.TryComp(raidMapComponent.GridUid, out var gridComponent))
            return new List<KsRaidResponseSite>();

        var grid = new Entity<MapGridComponent>(raidMapComponent.GridUid, gridComponent);
        var random = new System.Random(unchecked(raidMapComponent.Seed * 31 + 41));
        var firstBearing = new Angle(random.NextDouble() * Math.Tau);

        var contractors = new List<(EntityUid Uid, Vector2 Position)>();
        foreach (var contractorUid in raid.Comp1.Contractors)
        {
            if (IsContractorOnMap(contractorUid, raid.Owner))
                contractors.Add((contractorUid, Vector2.Transform(_transformSystem.GetWorldPosition(contractorUid), _transformSystem.GetInvWorldMatrix(grid.Owner))));
        }

        var roomTiles = GetSiteTiles(raidMapComponent, grid, responseComponent);
        var centre = TileCentre(raid.Comp1.Centre);

        for (var pass = 0; pass < 3 && best.Count < responseComponent.SquadCount; pass++)
        {
            var separation = pass == 0 ? responseComponent.MinSeparation : Angle.Zero;
            var clearance = pass == 2 ? responseComponent.ContractorClearance / 2f : responseComponent.ContractorClearance;
            var options = GetSiteOptions(roomTiles, contractors, clearance, centre, squadSize, responseComponent.SquadSpread);
            var maxRadius = 1f;
            foreach (var option in options)
            {
                maxRadius = MathF.Max(maxRadius, option.Radius);
            }

            for (var turn = 0; turn < (pass == 0 ? BearingTurns : 1) && best.Count < responseComponent.SquadCount; turn++)
            {
                var picked = PickOptions(raid, grid, responseComponent, options, contractors, firstBearing + new Angle(BearingTurn.Theta * turn), separation, maxRadius);
                if (picked.Count > best.Count)
                    best = picked;
            }
        }

        var sites = new List<KsRaidResponseSite>();
        foreach (var option in best)
        {
            sites.Add(new KsRaidResponseSite { Anchor = option.Anchor, Tiles = option.Tiles });
        }

        return sites;
    }

    /// <summary>
    ///     Every room a squad may come in by, with its tiles that are far enough from the insertions and extraction
    ///         points and free to stand on. What contractors are near is left to each pass.
    /// </summary>
    private List<(int Room, List<Vector2i> Tiles)> GetSiteTiles(KsRaidMapComponent raidMapComponent, Entity<MapGridComponent> grid, KsRaidResponseComponent responseComponent)
    {
        var roomTiles = new List<(int Room, List<Vector2i> Tiles)>();
        for (var roomIndex = 0; roomIndex < raidMapComponent.Rooms.Count; roomIndex++)
        {
            var room = raidMapComponent.Rooms[roomIndex];
            if (!IsSiteRoom(raidMapComponent, room))
                continue;

            var tiles = new List<Vector2i>();
            foreach (var tile in room.Tiles)
            {
                if (!raidMapComponent.Distance.TryGetValue(tile, out var distance)
                    || distance < responseComponent.MinInsertionDistance
                    || IsNearExtraction(raidMapComponent, tile, responseComponent.ExtractionClearance)
                    || !IsTileFree(grid, tile))
                    continue;

                tiles.Add(tile);
            }

            if (tiles.Count > 0)
                roomTiles.Add((roomIndex, tiles));
        }

        return roomTiles;
    }

    /// <summary>
    ///     Outside the core: an outer room on a map with one, else a room short of the deepest zone (any room, on a map
    ///         of one zone).
    /// </summary>
    private static bool IsSiteRoom(KsRaidMapComponent raidMapComponent, KsRaidRoom room)
    {
        if (raidMapComponent.CoreBounds != null)
            return room.Role == KsRaidRoomRole.Outer;

        return room.Zone < raidMapComponent.DeepestZone || raidMapComponent.DeepestZone == 0;
    }

    private static bool IsNearExtraction(KsRaidMapComponent raidMapComponent, Vector2i tile, int clearance)
    {
        foreach (var extractionTile in raidMapComponent.ExtractionTiles)
        {
            if (Math.Max(Math.Abs(tile.X - extractionTile.X), Math.Abs(tile.Y - extractionTile.Y)) < clearance)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Nothing anchored on it that stops a mob, and no mob on it.
    /// </summary>
    private bool IsTileFree(Entity<MapGridComponent> grid, Vector2i tile)
    {
        if (_turfSystem.IsTileBlocked(grid.Owner, tile, CollisionGroup.MobMask, grid: grid.Comp))
            return false;

        _mobsOnTile.Clear();
        _entityLookupSystem.GetEntitiesInRange(_mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile), OnTileRange, _mobsOnTile);
        return _mobsOnTile.Count == 0;
    }

    /// <summary>
    ///     Each room that has room for a whole squad clear of every contractor: its anchor is the tile with the most
    ///         others within the spread, then the lowest; the members take the anchor and the nearest others to it.
    /// </summary>
    private List<SiteOption> GetSiteOptions(
        List<(int Room, List<Vector2i> Tiles)> roomTiles,
        List<(EntityUid Uid, Vector2 Position)> contractors,
        float clearance,
        Vector2 centre,
        int squadSize,
        int spread)
    {
        var options = new List<SiteOption>();
        var clearanceSquared = clearance * clearance;
        foreach (var (roomIndex, allTiles) in roomTiles)
        {
            var tiles = allTiles.FindAll(tile =>
            {
                foreach (var (_, position) in contractors)
                {
                    if ((TileCentre(tile) - position).LengthSquared() < clearanceSquared)
                        return false;
                }

                return true;
            });

            Vector2i? anchor = null;
            var anchorNeighbours = -1;
            foreach (var tile in tiles)
            {
                var neighbours = 0;
                foreach (var other in tiles)
                {
                    if (other != tile && IsWithinSpread(tile, other, spread))
                        neighbours++;
                }

                if (neighbours < squadSize - 1 || anchor is { } current && !IsBetterAnchor(tile, neighbours, current, anchorNeighbours))
                    continue;

                anchor = tile;
                anchorNeighbours = neighbours;
            }

            if (anchor is not { } anchorTile)
                continue;

            var members = tiles.FindAll(tile => tile != anchorTile && IsWithinSpread(anchorTile, tile, spread));
            members.Sort((first, second) =>
            {
                var byDistance = (first - anchorTile).LengthSquared.CompareTo((second - anchorTile).LengthSquared);
                return byDistance != 0 ? byDistance : CompareTiles(first, second);
            });

            var memberTiles = new List<Vector2i> { anchorTile };
            memberTiles.AddRange(members.GetRange(0, squadSize - 1));

            var offset = TileCentre(anchorTile) - centre;
            options.Add(new SiteOption(roomIndex, anchorTile, memberTiles, offset.ToAngle(), offset.Length()));
        }

        return options;
    }

    private static bool IsWithinSpread(Vector2i first, Vector2i second, int spread)
    {
        return Math.Max(Math.Abs(first.X - second.X), Math.Abs(first.Y - second.Y)) <= spread;
    }

    /// <summary>
    ///     Of two tiles with room round them, the one with more; then the lower.
    /// </summary>
    private static bool IsBetterAnchor(Vector2i tile, int neighbours, Vector2i current, int currentNeighbours)
    {
        if (neighbours != currentNeighbours)
            return neighbours > currentNeighbours;

        return CompareTiles(tile, current) < 0;
    }

    private static int CompareTiles(Vector2i first, Vector2i second)
    {
        var byX = first.X.CompareTo(second.X);
        return byX != 0 ? byX : first.Y.CompareTo(second.Y);
    }

    /// <summary>
    ///     A room for each squad in turn: the one best on its bearing and towards the edge, not taken, far enough round
    ///         from the sites taken already, and out of every contractor's sight.
    /// </summary>
    private List<SiteOption> PickOptions(
        Entity<KsRaidResponseStateComponent, KsRaidMapComponent> raid,
        Entity<MapGridComponent> grid,
        KsRaidResponseComponent responseComponent,
        List<SiteOption> options,
        List<(EntityUid Uid, Vector2 Position)> contractors,
        Angle firstBearing,
        Angle separation,
        float maxRadius)
    {
        var picked = new List<SiteOption>();
        for (var squad = 0; squad < responseComponent.SquadCount; squad++)
        {
            var bearing = firstBearing + new Angle(Math.Tau * squad / responseComponent.SquadCount);
            var ranked = new List<SiteOption>(options);
            ranked.Sort((first, second) =>
            {
                var byScore = Score(second, bearing, responseComponent.RadialWeight, maxRadius).CompareTo(Score(first, bearing, responseComponent.RadialWeight, maxRadius));
                return byScore != 0 ? byScore : CompareTiles(first.Anchor, second.Anchor);
            });

            foreach (var option in ranked)
            {
                if (picked.Exists(taken => taken.Room == option.Room
                                           || Math.Abs(Angle.ShortestDistance(taken.Bearing, option.Bearing).Theta) < separation.Theta)
                    || IsSeen(grid, option.Anchor, contractors, responseComponent.ContractorSightRange))
                    continue;

                picked.Add(option);
                break;
            }
        }

        return picked;
    }

    private static double Score(SiteOption option, Angle bearing, float radialWeight, float maxRadius)
    {
        return Math.Cos(Angle.ShortestDistance(option.Bearing, bearing).Theta) + radialWeight * option.Radius / maxRadius;
    }

    private bool IsSeen(Entity<MapGridComponent> grid, Vector2i tile, List<(EntityUid Uid, Vector2 Position)> contractors, float sightRange)
    {
        var tileCoordinates = _transformSystem.ToMapCoordinates(_mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile));
        foreach (var (contractorUid, _) in contractors)
        {
            if (_examineSystem.InRangeUnOccluded(contractorUid, tileCoordinates, sightRange))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The squads step out of the rifts.
    /// </summary>
    private void Arrive(Entity<KsRaidResponseStateComponent, KsRaidMapComponent> raid, KsRaidResponseComponent responseComponent)
    {
        var stateComponent = raid.Comp1;
        var now = _gameTiming.CurTime;
        var members = 0;

        _gridQuery.TryComp(raid.Comp2.GridUid, out var gridComponent);
        foreach (var site in stateComponent.Sites)
        {
            if (site.RiftUid is { } riftUid)
                QueueDel(riftUid);

            site.RiftUid = null;
            if (gridComponent == null)
                continue;

            var squad = new KsRaidResponseSquad();
            for (var index = 0; index < responseComponent.Squad.Count; index++)
            {
                var coordinates = _mapSystem.GridTileToLocal(raid.Comp2.GridUid, gridComponent, index < site.Tiles.Count ? site.Tiles[index] : site.Anchor);
                if (SpawnMember(responseComponent.Squad[index], coordinates) is { } memberUid)
                {
                    _raidPopulationSystem.PrepareNpc(memberUid);
                    squad.Members.Add(memberUid);
                }

                if (responseComponent.ArrivalEffect is { } arrivalEffect)
                    SpawnAtPosition(arrivalEffect, coordinates);
            }

            _audioSystem.PlayPvs(responseComponent.ArrivalSound, _mapSystem.GridTileToLocal(raid.Comp2.GridUid, gridComponent, site.Anchor));
            if (squad.Members.Count == 0)
                continue;

            stateComponent.Squads.Add(squad);
            members += squad.Members.Count;
        }

        stateComponent.DeployedAt = now;
        stateComponent.NextOrder = now;
        stateComponent.NextCheck = now;
        stateComponent.Phase = stateComponent.Squads.Count > 0 ? KsRaidResponsePhase.Deployed : KsRaidResponsePhase.Holding;

        var ev = new KsRaidResponseInsertedEvent(stateComponent.RuleUid, raid.Owner, stateComponent.Squads.Count, members);
        RaiseLocalEvent(ref ev);
    }

    /// <summary>
    ///     Spawns one member and returns the mob: the entity itself, or what its spawner made where it stood.
    /// </summary>
    private EntityUid? SpawnMember(EntProtoId prototype, EntityCoordinates coordinates)
    {
        _mobsOnTile.Clear();
        _entityLookupSystem.GetEntitiesInRange(coordinates, OnTileRange, _mobsOnTile);
        var before = new HashSet<EntityUid>();
        foreach (var mob in _mobsOnTile)
        {
            before.Add(mob.Owner);
        }

        var spawnedUid = SpawnAtPosition(prototype, coordinates);
        if (!TerminatingOrDeleted(spawnedUid) && _mobStateQuery.HasComp(spawnedUid))
            return spawnedUid;

        _mobsOnTile.Clear();
        _entityLookupSystem.GetEntitiesInRange(coordinates, OnTileRange, _mobsOnTile);
        foreach (var mob in _mobsOnTile)
        {
            if (!before.Contains(mob.Owner))
                return mob.Owner;
        }

        Log.Warning($"Raid response member {prototype} made no mob at {coordinates}.");
        return null;
    }

    /// <summary>
    ///     The tile the squads make for: nearest the core's middle, or with no core the middle of every reachable room
    ///         tile, among the reachable tiles.
    /// </summary>
    private static Vector2i FindCentre(KsRaidMapComponent raidMapComponent)
    {
        Vector2 aim;
        if (raidMapComponent.CoreBounds is { } coreBounds)
            aim = coreBounds.Center;
        else
        {
            var sum = Vector2.Zero;
            var count = 0;
            foreach (var room in raidMapComponent.Rooms)
            {
                foreach (var tile in room.Tiles)
                {
                    if (!raidMapComponent.Distance.ContainsKey(tile))
                        continue;

                    sum += TileCentre(tile);
                    count++;
                }
            }

            aim = count > 0 ? sum / count : Vector2.Zero;
        }

        var centre = Vector2i.Zero;
        var centreDistance = float.MaxValue;
        foreach (var tile in raidMapComponent.Distance.Keys)
        {
            var distance = (TileCentre(tile) - aim).LengthSquared();
            if (distance > centreDistance || distance == centreDistance && CompareTiles(tile, centre) > 0)
                continue;

            centre = tile;
            centreDistance = distance;
        }

        return centre;
    }

    private static Vector2 TileCentre(Vector2i tile)
    {
        return new Vector2(tile.X + 0.5f, tile.Y + 0.5f);
    }
}
