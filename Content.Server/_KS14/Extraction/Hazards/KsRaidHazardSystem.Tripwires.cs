using System.Linq;
using System.Numerics;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Security;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Hazards;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Hazards;

public sealed partial class KsRaidHazardSystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private KsRaidTileSystem _raidTileSystem = default!;
    [Dependency] private EntityQuery<KsRaidSecurityComponent> _securityQuery = default!;
    [Dependency] private EntityQuery<KsRaidPowerComponent> _powerQuery = default!;

    internal static readonly Angle WorldVecOffset = Angle.FromDegrees(90);

    /// <summary>
    ///     Puts tripwire posts across the passages of every zone that asks for them, per group: a section of corridor
    ///         exactly as wide as the beam, wall to wall, straight for a tile either way, outside rooms and doors, away
    ///         from the insertions and from every other fixture. Posts and their beams are reserved.
    /// </summary>
    private void PlaceTripwires(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        KsRaidHazardComponent hazardComponent,
        System.Random random)
    {
        if (!theme.Zones.Exists(zone => zone.Tripwires != null))
            return;

        var tiles = _raidTileSystem.ClassifyTiles(grid);
        var zoneOfTile = _raidTileSystem.GetZoneOfTiles(raidMap.Comp, grid);

        var reserved = new HashSet<Vector2i>(hazardComponent.ReservedTiles);
        reserved.UnionWith(raidMap.Comp.InsertionTiles);
        reserved.UnionWith(raidMap.Comp.ExtractionTiles);

        // Fixtures a post keeps its distance from.
        var sites = new List<Vector2i>();
        if (_powerQuery.TryComp(raidMap.Owner, out var powerComponent))
        {
            reserved.UnionWith(powerComponent.PlantTiles);
            sites.AddRange(powerComponent.PlantTiles);
        }

        if (_securityQuery.TryComp(raidMap.Owner, out var securityComponent))
        {
            reserved.UnionWith(securityComponent.ReservedTiles);
            sites.AddRange(securityComponent.ReservedTiles);
        }

        var roomTiles = new HashSet<Vector2i>();
        foreach (var room in raidMap.Comp.Rooms)
        {
            roomTiles.UnionWith(room.Tiles);
        }

        var lengthOfPost = new Dictionary<string, int>();
        var candidates = GetTripwireCandidates(raidMap.Comp, theme, tiles, zoneOfTile, roomTiles, reserved, lengthOfPost);
        var groups = GetGroups(raidMap.Comp);
        var candidatesOfGroup = new List<TripwireCandidate>[groups.Count];
        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            candidatesOfGroup[groupIndex] = new List<TripwireCandidate>();
        }

        foreach (var candidate in candidates)
        {
            var groupIndex = GetGroupIndexOfTile(raidMap.Comp, groups, candidate.Start, zoneOfTile[candidate.Start]);
            if (groupIndex >= 0)
                candidatesOfGroup[groupIndex].Add(candidate);
        }

        var perZone = new Dictionary<int, int>();
        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            var zone = groups[groupIndex].Zone;
            if (theme.Zones[zone].Tripwires is not { } settings)
                continue;

            // Drawn for every group, so the stream does not depend on what the others came to.
            var countRoll = random.Next(settings.MinPerGroup, Math.Max(settings.MinPerGroup, settings.MaxPerGroup) + 1);
            var groupCandidates = candidatesOfGroup[groupIndex];
            Shuffle(groupCandidates, random);

            var placed = 0;
            foreach (var candidate in groupCandidates)
            {
                if (placed >= countRoll)
                    break;

                if (candidate.Settings != settings
                    || !IsTripwireSiteClear(raidMap.Comp, candidate, settings, reserved, sites))
                {
                    continue;
                }

                // Either end of the section may hold the post.
                var flipRoll = random.Next(2);
                var post = flipRoll == 0
                    ? candidate
                    : candidate with { Start = candidate.Start + candidate.Direction * (candidate.Length - 1), Direction = -candidate.Direction };

                var postUid = SpawnTripwire(grid, settings, post);
                hazardComponent.Tripwires.Add(postUid);
                perZone[zone] = perZone.GetValueOrDefault(zone) + 1;
                placed++;

                for (var step = 0; step < post.Length; step++)
                {
                    var beamTile = post.Start + post.Direction * step;
                    reserved.Add(beamTile);
                    hazardComponent.ReservedTiles.Add(beamTile);
                }

                sites.Add(post.Start);
                sites.Add(post.Start + post.Direction * (post.Length - 1));
            }
        }

        Log.Info($"Raid map for theme {raidMap.Comp.Theme} (seed {raidMap.Comp.Seed}) got {hazardComponent.Tripwires.Count} tripwires ({string.Join(", ", perZone.OrderBy(pair => pair.Key).Select(pair => $"zone {pair.Key}: {pair.Value}"))})");
    }

    /// <summary>
    ///     A section of passage a beam can span: <paramref name="Length"/> tiles from <paramref name="Start"/> along
    ///         <paramref name="Direction"/>.
    /// </summary>
    private readonly record struct TripwireCandidate(Vector2i Start, Vector2i Direction, int Length, KsRaidZoneTripwires Settings);

    private List<TripwireCandidate> GetTripwireCandidates(
        KsRaidMapComponent raidMap,
        KsRaidThemePrototype theme,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Dictionary<Vector2i, int> zoneOfTile,
        HashSet<Vector2i> roomTiles,
        HashSet<Vector2i> reserved,
        Dictionary<string, int> lengthOfPost)
    {
        var candidates = new List<TripwireCandidate>();
        var starts = new List<Vector2i>(raidMap.Distance.Keys);

        // The dictionary's order is not the seed's.
        starts.Sort((first, second) =>
        {
            var byX = first.X.CompareTo(second.X);
            return byX != 0 ? byX : first.Y.CompareTo(second.Y);
        });

        foreach (var start in starts)
        {
            if (!zoneOfTile.TryGetValue(start, out var zone) || theme.Zones[zone].Tripwires is not { } settings)
                continue;

            if (!lengthOfPost.TryGetValue(settings.Tripwire.Id, out var length))
            {
                length = ProtoMan.Index(settings.Tripwire).TryComp<KsTripwireComponent>(out var tripwireComponent, Factory)
                    ? tripwireComponent.Length
                    : 0;
                lengthOfPost[settings.Tripwire.Id] = length;
            }

            if (length < 1)
                continue;

            // The section is listed once, from its lower end, along an axis that is positive.
            foreach (var direction in new[] { new Vector2i(1, 0), new Vector2i(0, 1) })
            {
                if (IsTripwireSection(raidMap, tiles, roomTiles, reserved, start, direction, length))
                    candidates.Add(new TripwireCandidate(start, direction, length, settings));
            }
        }

        return candidates;
    }

    /// <summary>
    ///     Whether <paramref name="length"/> tiles from <paramref name="start"/> along <paramref name="direction"/> are
    ///         a straight stretch of passage of exactly that width: all free corridor, closed by a wall at both ends, and
    ///         the same for the stretch one step on each side along the passage.
    /// </summary>
    private static bool IsTripwireSection(
        KsRaidMapComponent raidMap,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> roomTiles,
        HashSet<Vector2i> reserved,
        Vector2i start,
        Vector2i direction,
        int length)
    {
        var along = new Vector2i(direction.Y, direction.X);
        foreach (var shift in new[] { Vector2i.Zero, along, -along })
        {
            var first = start + shift;
            if (!IsTripwireTileBlocked(tiles, first - direction)
                || !IsTripwireTileBlocked(tiles, first + direction * length))
            {
                return false;
            }

            for (var step = 0; step < length; step++)
            {
                var tile = first + direction * step;
                var flags = KsRaidTileSystem.GetFlags(tiles, tile);
                if ((flags & KsRaidTileFlags.Free) == 0
                    || (flags & KsRaidTileFlags.Door) != 0
                    || roomTiles.Contains(tile)
                    || !raidMap.Distance.ContainsKey(tile)
                    || (shift == Vector2i.Zero && reserved.Contains(tile)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsTripwireTileBlocked(Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile)
    {
        return (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Blocked) != 0;
    }

    private static bool IsTripwireSiteClear(
        KsRaidMapComponent raidMap,
        TripwireCandidate candidate,
        KsRaidZoneTripwires settings,
        HashSet<Vector2i> reserved,
        List<Vector2i> sites)
    {
        for (var step = 0; step < candidate.Length; step++)
        {
            var tile = candidate.Start + candidate.Direction * step;
            if (reserved.Contains(tile)
                || !raidMap.Distance.TryGetValue(tile, out var distance)
                || distance <= settings.SafeDistance)
            {
                return false;
            }
        }

        var end = candidate.Start + candidate.Direction * (candidate.Length - 1);
        return !sites.Exists(site =>
            Math.Max(Math.Abs(site.X - candidate.Start.X), Math.Abs(site.Y - candidate.Start.Y)) < settings.MinSpacing
            || Math.Max(Math.Abs(site.X - end.X), Math.Abs(site.Y - end.Y)) < settings.MinSpacing);
    }

    /// <summary>
    ///     The group, of those of the zone, whose nearest room is nearest the tile; -1 if the zone has none.
    /// </summary>
    private static int GetGroupIndexOfTile(
        KsRaidMapComponent raidMap,
        List<(int Zone, List<int> Rooms)> groups,
        Vector2i tile,
        int zone)
    {
        var bestGroup = -1;
        var bestDistance = int.MaxValue;
        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            if (groups[groupIndex].Zone != zone)
                continue;

            foreach (var roomIndex in groups[groupIndex].Rooms)
            {
                var bounds = raidMap.Rooms[roomIndex].Bounds;
                var distance = Math.Max(
                    Math.Max(bounds.Left - tile.X, tile.X - (bounds.Right - 1)),
                    Math.Max(bounds.Bottom - tile.Y, tile.Y - (bounds.Top - 1)));
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                bestGroup = groupIndex;
            }
        }

        return bestGroup;
    }

    private EntityUid SpawnTripwire(Entity<MapGridComponent> grid, KsRaidZoneTripwires settings, TripwireCandidate post)
    {
        var coordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, post.Start);
        var facing = new Vector2(post.Direction.X, post.Direction.Y).ToAngle() + WorldVecOffset;
        var postUid = SpawnAttachedTo(settings.Tripwire, coordinates, rotation: facing);

        var transformComponent = Transform(postUid);
        if (!transformComponent.Anchored)
            _transformSystem.AnchorEntity((postUid, transformComponent));

        return postUid;
    }

    internal static void Shuffle<T>(List<T> list, System.Random random)
    {
        for (var index = list.Count - 1; index > 0; index--)
        {
            var other = random.Next(index + 1);
            (list[index], list[other]) = (list[other], list[index]);
        }
    }
}
