using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Extraction.Generation;

public sealed partial class KsRaidLayoutSystem
{
    /// <summary>
    ///     The free room tiles insertions and extractions may be picked from.
    /// </summary>
    private static void CollectTilePools(KsRaidLayoutBuild build)
    {
        // Nobody is put into the core, its connectors or a gate; extraction points stay out of them unless the theme
        // says, and never stand in a gate. On a sectored map nobody is put into the belt either, nor into a sector
        // whose kind avoids it while another will take them.
        foreach (var room in build.Rooms)
        {
            if (room.Role == KsRaidRoomRole.Gate || !KsRaidTileSystem.RoomTakes(room, KsRaidRoomPart.Points))
                continue;

            var isOuter = room.Role == KsRaidRoomRole.Outer;
            if (!isOuter && !build.Theme.AllowCoreExtraction)
                continue;

            var insertable = isOuter && (!build.RingZones || room.Ring == KsRaidRing.Outer);
            var avoided = build.RingZones && build.Theme.Zones[room.Zone].AvoidInsertions;
            var candidates = !insertable ? null : avoided ? build.AvoidedInsertionCandidates : build.InsertionCandidates;

            foreach (var tile in room.Tiles)
            {
                if ((build.Tiles[tile] & KsTileWalkFlags.Free) == 0)
                    continue;

                build.ExtractionPool.Add(tile);
                candidates?.Add(tile);
            }
        }
    }

    /// <summary>
    ///     Far enough by foot from the core: every way in is a walk round to a connector, never a straight run. Null where the
    ///         theme asks for no such thing.
    /// </summary>
    private static Predicate<Vector2i>? GetFarEnoughRule(KsRaidLayoutBuild build)
    {
        var ratio = build.Theme.MinCoreWalkRatio;
        if (!build.RingZones || ratio <= 0f || build.Core is not { } core)
            return null;

        var coreWalk = KsRaidTileGraph.WalkingDistance(build.Tiles, build.Connectors.ConvertAll(connector => connector.InnerDoor));
        var coreBounds = core.Bounds;
        return tile => coreWalk.TryGetValue(tile, out var walk) && walk >= ratio * DistanceToBox(tile, coreBounds);
    }

    /// <summary>
    ///     Straight-line distance from a tile's centre to the nearest point of a box of tiles (exclusive of its right
    ///         and top); 0 inside it.
    /// </summary>
    private static float DistanceToBox(Vector2i tile, Box2i box)
    {
        var x = tile.X + 0.5f;
        var y = tile.Y + 0.5f;
        var dx = Math.Max(Math.Max(box.Left - x, x - box.Right), 0f);
        var dy = Math.Max(Math.Max(box.Bottom - y, y - box.Top), 0f);
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    private static bool TryPickInsertionPoints(KsRaidLayoutBuild build, [NotNullWhen(false)] out string? failure)
    {
        var theme = build.Theme;
        if (PickInsertions(build.Tiles, build.InsertionCandidates, build.AvoidedInsertionCandidates, build.FarEnough, theme.InsertionCount, build.Random) is not { } insertions)
        {
            failure = build.FarEnough != null
                ? $"too few free outer-ring room tiles walk at least {theme.MinCoreWalkRatio} times their distance to the core, for {theme.InsertionCount} insertions"
                : $"too few free room tiles for {theme.InsertionCount} insertions";
            return false;
        }

        build.Insertions = insertions;
        failure = null;
        return true;
    }

    /// <summary>
    ///     Walking distance from the insertions, per tile and, the nearest of its tiles, per room.
    /// </summary>
    private static void AssignRoomDistances(KsRaidLayoutBuild build)
    {
        build.Distance = KsRaidTileGraph.WalkingDistance(build.Tiles, build.Insertions);

        foreach (var room in build.Rooms)
        {
            room.Distance = int.MaxValue;
            foreach (var tile in room.Tiles)
            {
                room.Distance = Math.Min(room.Distance, build.Distance[tile]);
            }
        }
    }

    /// <summary>
    ///     The extraction points: the exits that are rooms stand on their rooms; the rest are picked spread out from those.
    /// </summary>
    private static bool TryPickExtractions(KsRaidLayoutBuild build, [NotNullWhen(false)] out string? failure)
    {
        var theme = build.Theme;
        var extractionCandidates = new List<Vector2i>();
        foreach (var tile in build.ExtractionPool)
        {
            if (build.Distance[tile] >= theme.MinExtractionDistance)
                extractionCandidates.Add(tile);
        }

        build.RoomExits = PickExitRoomTiles(theme, build.SpecialRoomPlan, build.RoomRecords, build.RaidRoomOf, build.Rooms, build.Distance, out build.RetiredExitRooms);
        var roomExits = build.RoomExits;

        if (extractionCandidates.Count < theme.ExtractionCount - roomExits.Count)
        {
            failure = $"{extractionCandidates.Count} free room tiles at least {theme.MinExtractionDistance} steps from an insertion, for {theme.ExtractionCount - roomExits.Count} extractions";
            return false;
        }

        build.Extractions = PickSpreadOut(
            build.Tiles,
            extractionCandidates,
            theme.ExtractionCount,
            build.Random,
            alreadyPicked: roomExits.Count > 0 ? roomExits : null);

        failure = null;
        return true;
    }

    /// <summary>
    ///     The insertions, spread out: from the <paramref name="preferred"/> tiles while they last, then from the
    ///         <paramref name="avoided"/> ones (sectors that avoid insertions while another will take them), both only
    ///         where <paramref name="farEnough"/> allows. Null if both together are too few for <paramref name="count"/>.
    ///         With <paramref name="alreadyPicked"/>, <paramref name="count"/> more spread out from those, which lead the list.
    /// </summary>
    internal static List<Vector2i>? PickInsertions(
        Dictionary<Vector2i, KsTileWalkFlags> tiles,
        List<Vector2i> preferred,
        List<Vector2i> avoided,
        Predicate<Vector2i>? farEnough,
        int count,
        System.Random random,
        List<Vector2i>? alreadyPicked = null)
    {
        if (farEnough != null)
        {
            preferred = preferred.FindAll(farEnough);
            avoided = avoided.FindAll(farEnough);
        }

        preferred.Sort(KsTileOrder.Compare);
        avoided.Sort(KsTileOrder.Compare);
        if (preferred.Count + avoided.Count < count)
            return null;

        var total = count + (alreadyPicked?.Count ?? 0);
        var picked = PickSpreadOut(tiles, preferred, total - count + Math.Min(count, preferred.Count), random, alreadyPicked);
        return picked.Count < total ? PickSpreadOut(tiles, avoided, total, random, alreadyPicked: picked) : picked;
    }

    /// <summary>
    ///     Farthest-point sampling: the first pick is random, each next one is the candidate farthest by foot from
    ///         those already picked (ties broken at random). With <paramref name="alreadyPicked"/>, goes on from those
    ///         (kept, first in the list) up to <paramref name="count"/> in all.
    /// </summary>
    private static List<Vector2i> PickSpreadOut(
        Dictionary<Vector2i, KsTileWalkFlags> tiles,
        List<Vector2i> candidates,
        int count,
        System.Random random,
        List<Vector2i>? alreadyPicked = null)
    {
        var picked = alreadyPicked != null ? new List<Vector2i>(alreadyPicked) : new List<Vector2i>();
        if (count <= picked.Count || candidates.Count == 0)
            return picked;

        if (picked.Count == 0)
            picked.Add(candidates[random.Next(candidates.Count)]);

        var farthest = new List<Vector2i>();
        while (picked.Count < count)
        {
            var distance = KsRaidTileGraph.WalkingDistance(tiles, picked);
            var best = -1;
            farthest.Clear();

            foreach (var candidate in candidates)
            {
                // Every candidate is in the same network as the picks, so each has a distance.
                var candidateDistance = distance[candidate];
                if (candidateDistance < best)
                    continue;

                if (candidateDistance > best)
                {
                    best = candidateDistance;
                    farthest.Clear();
                }

                farthest.Add(candidate);
            }

            picked.Add(farthest[random.Next(farthest.Count)]);
        }

        return picked;
    }
}
