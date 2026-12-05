using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Shared._KS14.Extraction.Themes;

namespace Content.Server._KS14.Extraction.Population;

// The strays of the zones that have them (KsRaidZone.Strays): placed over the outer ring before the zones' own NPCs.
public sealed partial class KsRaidPopulationSystem
{
    /// <summary>
    ///     The opening's strays, over <paramref name="rooms"/> in their shuffled order: each outer-ring room of a zone
    ///         with strays draws <see cref="KsRaidZoneStrays.RoomChance"/>, and one that passes and is clear of the
    ///         turrets gets some. Every such room clear of the turrets joins the zone's stray group, so arrivals spread
    ///         over all of them. No draw is made for a room whose zone has none. Lazy, as <see cref="Populate"/> is.
    /// </summary>
    private IEnumerable<KsRaidSpawn> PopulateStrays(
        Entity<KsRaidMapComponent> raidMap,
        KsRaidPopulationRun run,
        List<KsRaidRoom> rooms)
    {
        List<Vector2i>? turretTiles = null;
        foreach (var room in rooms)
        {
            if (room.Zone < 0
                || room.Zone >= run.Theme.Zones.Count
                || run.Theme.Zones[room.Zone].Strays is not { } strays
                || room.Ring != KsRaidRing.Outer
                || !KsRaidTileSystem.RoomTakes(room, KsRaidRoomPart.Npcs))
                continue;

            var gets = run.Random.NextDouble() < strays.RoomChance;
            if (strays.TurretClearance > 0)
            {
                turretTiles ??= GetTurretTiles(raidMap, run);
                if (IsWithin(room.Tiles, turretTiles, strays.TurretClearance))
                    continue;
            }

            var source = KsRaidNpcSource.OfStrays(strays);
            var group = EnsureReinforcementGroup(run, room, source);
            if (!gets)
                continue;

            var candidates = GetRoomCandidates(run, room);
            foreach (var spawn in SpawnRoomNpcs(run, source, group, candidates, GetNpcCap(run)))
            {
                if (spawn.Kind == KsRaidSpawnKind.Npc)
                    run.Npcs++;

                yield return spawn;
            }
        }
    }

    /// <summary>
    ///     Takes out of <paramref name="candidates"/>, and returns, those within <paramref name="separation"/> of a
    ///         stray standing now. Order is kept on both sides.
    /// </summary>
    private static List<Vector2i> TakeNearStrays(KsRaidPopulationRun run, List<Vector2i> candidates, int separation)
    {
        var near = new List<Vector2i>();
        if (run.StrayTiles.Count == 0)
            return near;

        candidates.RemoveAll(tile =>
        {
            if (!IsWithin(tile, run.StrayTiles, separation))
                return false;

            near.Add(tile);
            return true;
        });

        return near;
    }

    private List<Vector2i> GetTurretTiles(Entity<KsRaidMapComponent> raidMap, KsRaidPopulationRun run)
    {
        var tiles = new List<Vector2i>();
        if (!TryComp<KsRaidHazardComponent>(raidMap.Owner, out var hazardComponent))
            return tiles;

        foreach (var turretUid in hazardComponent.Turrets)
        {
            if (!TerminatingOrDeleted(turretUid))
                tiles.Add(_mapSystem.TileIndicesFor(run.Grid.Owner, run.Grid.Comp, Transform(turretUid).Coordinates));
        }

        return tiles;
    }

    private static bool IsWithin(List<Vector2i> tiles, List<Vector2i> others, int range)
    {
        foreach (var tile in tiles)
        {
            if (IsWithin(tile, others, range))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether any of <paramref name="others"/> is within <paramref name="range"/> of <paramref name="tile"/>,
    ///         Chebyshev.
    /// </summary>
    private static bool IsWithin(Vector2i tile, List<Vector2i> others, int range)
    {
        foreach (var other in others)
        {
            if (Math.Max(Math.Abs(tile.X - other.X), Math.Abs(tile.Y - other.Y)) <= range)
                return true;
        }

        return false;
    }
}
