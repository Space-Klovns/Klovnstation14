using System.Linq;
using System.Numerics;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Security;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Hazards;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Hazards;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Prototypes;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Hazards;

public sealed partial class KsRaidHazardSystem
{
    [Dependency] private KsRaidTileSystem _raidTileSystem = default!;
    [Dependency] private KsRaidReservations _raidReservations = default!;
    [Dependency] private EntityQuery<KsRaidSecurityComponent> _securityQuery = default!;
    [Dependency] private EntityQuery<KsRaidPowerComponent> _powerQuery = default!;

    /// <summary>
    ///     Puts tripwire posts across the passages of every zone that asks for them, per group: a section of corridor
    ///         exactly as wide as the beam, wall to wall, straight for a tile either way, outside rooms and doors, away
    ///         from the insertions and from every other fixture. Posts and their beams are reserved.
    ///         Tripwires carry no hazard light (decided: they are no door or gate; the theme fields were dropped), so
    ///         nothing marks them but the posts.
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

        var reserved = _raidReservations.Collect(
            raidMap,
            KsRaidReserve.Hazards,
            KsRaidReserve.Insertions,
            KsRaidReserve.Extractions,
            KsRaidReserve.Plant,
            KsRaidReserve.PowerGrid,
            KsRaidReserve.Security);
        KsRaidTileSystem.ReserveRoomsWithout(raidMap.Comp, KsRaidRoomPart.Hazards, reserved);

        var roomTiles = new HashSet<Vector2i>();
        foreach (var room in raidMap.Comp.Rooms)
        {
            roomTiles.UnionWith(room.Tiles);
        }

        var candidates = GetTripwireCandidates(raidMap.Comp, theme, tiles, zoneOfTile, roomTiles, reserved);
        var groups = KsRaidTileSystem.GetGroups(raidMap.Comp);
        var candidatesOfGroup = GroupTripwireCandidates(raidMap.Comp, groups, zoneOfTile, candidates);
        var sites = GetTripwireKeepOffSites(raidMap);

        var perZone = PlacePerGroup(
            groups,
            zone => theme.Zones[zone].Tripwires,
            random,
            (groupIndex, settings, count) =>
            {
                var groupCandidates = candidatesOfGroup[groupIndex];
                KsRaidRandom.Shuffle(groupCandidates, random);
                return PlaceTripwiresInGroup(grid, hazardComponent, raidMap.Comp, groupCandidates, settings, count, reserved, sites, random);
            });

        Log.Info($"Raid map for theme {raidMap.Comp.Theme} (seed {raidMap.Comp.Seed}) got {hazardComponent.Tripwires.Count} tripwires ({DescribePerZone(perZone)})");
    }

    /// <summary>
    ///     Fixtures a post keeps its distance from: the plant and the security fixtures.
    /// </summary>
    private List<Vector2i> GetTripwireKeepOffSites(Entity<KsRaidMapComponent> raidMap)
    {
        var sites = new List<Vector2i>();
        if (_powerQuery.TryComp(raidMap.Owner, out var powerComponent))
            sites.AddRange(powerComponent.PlantTiles);

        if (_securityQuery.TryComp(raidMap.Owner, out var securityComponent))
            sites.AddRange(securityComponent.ReservedTiles);

        return sites;
    }

    private static List<TripwireCandidate>[] GroupTripwireCandidates(
        KsRaidMapComponent raidMap,
        List<(int Zone, List<int> Rooms)> groups,
        Dictionary<Vector2i, int> zoneOfTile,
        List<TripwireCandidate> candidates)
    {
        var candidatesOfGroup = new List<TripwireCandidate>[groups.Count];
        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            candidatesOfGroup[groupIndex] = new List<TripwireCandidate>();
        }

        foreach (var candidate in candidates)
        {
            var groupIndex = KsRaidTileSystem.GetGroupIndexOfTile(raidMap, groups, candidate.Start, zoneOfTile[candidate.Start]);
            if (groupIndex >= 0)
                candidatesOfGroup[groupIndex].Add(candidate);
        }

        return candidatesOfGroup;
    }

    /// <summary>
    ///     Places up to <paramref name="count"/> posts from the (shuffled) candidates of one group; returns how many.
    /// </summary>
    private int PlaceTripwiresInGroup(
        Entity<MapGridComponent> grid,
        KsRaidHazardComponent hazardComponent,
        KsRaidMapComponent raidMap,
        List<TripwireCandidate> groupCandidates,
        KsRaidZoneTripwires settings,
        int count,
        HashSet<Vector2i> reserved,
        List<Vector2i> sites,
        System.Random random)
    {
        var placed = 0;
        foreach (var candidate in groupCandidates)
        {
            if (placed >= count)
                break;

            if (candidate.Settings != settings || !IsTripwireSiteClear(raidMap, candidate, settings, reserved, sites))
                continue;

            // Either end of the section may hold the post.
            var flipRoll = random.Next(2);
            var post = flipRoll == 0
                ? candidate
                : candidate with { Start = candidate.Start + candidate.Direction * (candidate.Length - 1), Direction = -candidate.Direction };

            hazardComponent.Tripwires.Add(SpawnTripwire(grid, settings, post));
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

        return placed;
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
        HashSet<Vector2i> reserved)
    {
        // A post's length is read off its prototype once.
        var lengthOfPost = new Dictionary<EntProtoId, int>();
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

            EntProtoId post = settings.Tripwire;
            if (!lengthOfPost.TryGetValue(post, out var length))
            {
                // The prototype id is typed, so the prototype has the component.
                ProtoMan.Index(post).TryComp<KsTripwireComponent>(out var tripwireComponent, Factory);
                length = tripwireComponent!.Length;
                lengthOfPost[post] = length;
            }

            if (length < 1)
                continue;

            // The section is listed once, from its lower end, along an axis that is positive.
            foreach (var direction in new[] { new Vector2i(1, 0), new Vector2i(0, 1) })
            {
                // A beam as wide as the passage, straight for a section either way.
                if (KsRaidTileSystem.IsStraightSection(raidMap, tiles, roomTiles, reserved, start, direction, length, margin: 1))
                    candidates.Add(new TripwireCandidate(start, direction, length, settings));
            }
        }

        return candidates;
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
            KsTileMath.Chebyshev(site, candidate.Start) < settings.MinSpacing
            || KsTileMath.Chebyshev(site, end) < settings.MinSpacing);
    }

    private EntityUid SpawnTripwire(Entity<MapGridComponent> grid, KsRaidZoneTripwires settings, TripwireCandidate post)
    {
        return KsRaidHazardPlacement.SpawnAnchored(
            EntityManager,
            _mapSystem,
            _transformSystem,
            grid,
            settings.Tripwire,
            post.Start,
            KsTileMath.FacingAngle(post.Direction));
    }
}
