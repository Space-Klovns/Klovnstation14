#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Server.Light.Components;
using Content.Server.Atmos.Components;
using Content.Shared.Atmos;
using Content.Shared.Light.Components;
using Content.Shared.Wall;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     The facing check for a raid grid's wall mounts, shared by the tests that make raids: what stands on a wall tile
///         faces a walkable one, a light stands on a walkable one with a wall behind it.
/// </summary>
public static class KsRaidWallMountFacing
{
    /// <summary>
    ///     Every wall mount and light fitting of <paramref name="grid"/> that is wrong. <paramref name="prefix"/>, if
    ///         given, narrows the check to prototypes with that id prefix, whatever placed them; otherwise everything
    ///         that has a <see cref="WallMountComponent"/> is checked, and lights only when a prefix selects them.
    ///         <paramref name="skipIdPrefix"/> names the prototypes whose rotation points an arrow, not their face
    ///         (the raid's directional signs by default).
    /// </summary>
    public static List<string> FindProblems(
        IEntityManager entMan,
        Entity<MapGridComponent> grid,
        out int count,
        out int nonLights,
        string? prefix = null,
        string? skipIdPrefix = "SignDirectional")
    {
        var tileSystem = entMan.System<KsRaidTileSystem>();
        var mapSystem = entMan.System<SharedMapSystem>();
        var tiles = tileSystem.ClassifyTiles(grid);
        var problems = new List<string>();
        var mounted = new HashSet<EntityUid>();
        count = 0;
        nonLights = 0;

        var wallMounts = entMan.AllEntityQueryEnumerator<WallMountComponent, TransformComponent>();
        while (wallMounts.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.GridUid == grid.Owner)
                mounted.Add(uid);
        }

        if (prefix != null)
        {
            var lights = entMan.AllEntityQueryEnumerator<PoweredLightComponent, TransformComponent>();
            while (lights.MoveNext(out var uid, out _, out var transformComponent))
            {
                if (transformComponent.GridUid == grid.Owner)
                    mounted.Add(uid);
            }

            var emergency = entMan.AllEntityQueryEnumerator<EmergencyLightComponent, TransformComponent>();
            while (emergency.MoveNext(out var uid, out _, out var transformComponent))
            {
                if (transformComponent.GridUid == grid.Owner)
                    mounted.Add(uid);
            }
        }

        foreach (var uid in mounted.OrderBy(uid => uid.Id))
        {
            var name = entMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID ?? "(no prototype)";
            if ((skipIdPrefix != null && name.StartsWith(skipIdPrefix)) || (prefix != null && !name.StartsWith(prefix)))
                continue;

            var transformComponent = entMan.GetComponent<TransformComponent>(uid);
            var tile = mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates);
            var facingAngle = transformComponent.LocalRotation;
            var isLight = entMan.HasComponent<PoweredLightComponent>(uid) || entMan.HasComponent<EmergencyLightComponent>(uid);
            if (entMan.TryGetComponent<WallMountComponent>(uid, out var wallMountComponent) && !isLight)
                facingAngle += wallMountComponent.Direction;

            var facing = facingAngle.GetCardinalDir().ToIntVec();
            count++;
            if (!isLight)
                nonLights++;

            var onWall = (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Blocked) != 0;
            if (onWall && !KsRaidTileSystem.IsWalkable(tiles, tile + facing) && IsUnusableSide(entMan, mapSystem, grid, tile + facing))
                problems.Add($"{name} on the wall at {tile} faces {tile + facing}, which is no floor, holding {Describe(entMan, mapSystem, grid, tile + facing)} (open sides: {string.Join("", new[] { Direction.North, Direction.East, Direction.South, Direction.West }.Where(side => KsRaidTileSystem.IsWalkable(tiles, tile + side.ToIntVec())).Select(side => side.ToString()[0]))}, rotation {transformComponent.LocalRotation.Degrees}, tile flags {KsRaidTileSystem.GetFlags(tiles, tile + facing)})");
            else if (!onWall && (KsRaidTileSystem.GetFlags(tiles, tile - facing) & KsRaidTileFlags.Blocked) == 0)
                problems.Add($"{name} on the floor at {tile} has no wall behind it ({tile - facing})");
        }

        return problems;
    }

    /// <summary>
    ///     Whether the tile is no place to use a mount from: no floor, or a wall or window on it. Furniture is fine: an
    ///         APC above a rack is reached over it, and so is a window that only blocks one side.
    /// </summary>
    private static bool IsUnusableSide(IEntityManager entMan, SharedMapSystem mapSystem, Entity<MapGridComponent> grid, Vector2i tile)
    {
        if (!mapSystem.TryGetTileRef(grid.Owner, grid.Comp, tile, out var tileRef) || tileRef.Tile.IsEmpty)
            return true;

        return mapSystem.GetAnchoredEntities(grid.Owner, grid.Comp, tile)
            .Any(uid => entMan.TryGetComponent<AirtightComponent>(uid, out var airtight) && airtight.AirBlocked && airtight.CurrentAirBlockedDirection == (int) AtmosDirection.All);
    }

    private static string Describe(IEntityManager entMan, SharedMapSystem mapSystem, Entity<MapGridComponent> grid, Vector2i tile)
    {
        var names = mapSystem.GetAnchoredEntities(grid.Owner, grid.Comp, tile)
            .Select(uid => entMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID ?? "?");
        var tileName = mapSystem.TryGetTileRef(grid.Owner, grid.Comp, tile, out var tileRef) ? tileRef.Tile.TypeId.ToString() : "none";
        return $"[{string.Join(", ", names)}] on tile type {tileName}";
    }
}
