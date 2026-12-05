using System.Numerics;
using Content.Server._KS14.Extraction.Announcements;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.NPC.Home;
using Content.Shared._KS14.Extraction.Response;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Response;

public sealed partial class KsRaidOverrideSystem
{
    [SubscribeLocalEvent]
    private void OnRaidStarted(ref KsRaidStartedEvent args)
    {
        if (!_overrideQuery.TryComp(args.RuleUid, out var overrideComponent)
            || !_raidMapQuery.TryComp(args.RaidMapUid, out var raidMapComponent)
            || !_gridQuery.TryComp(raidMapComponent.GridUid, out var gridComponent))
            return;

        var stateComponent = EnsureComp<KsRaidOverrideStateComponent>(args.RaidMapUid);
        stateComponent.RuleUid = args.RuleUid;

        if (TryPlaceConsole((raidMapComponent.GridUid, gridComponent), raidMapComponent, overrideComponent, out var consoleUid, out var front))
        {
            stateComponent.ConsoleUid = consoleUid;
            stateComponent.ConsoleFront = front;
            return;
        }

        Log.Warning($"Raid override on {ToPrettyString(args.RaidMapUid)} found no place for its console; no override this raid.");
        stateComponent.Stage = KsRaidOverrideStage.Done;
    }

    /// <summary>
    ///     The reachable free tile nearest the centre with a wall behind it and open floor in front, away from doors and from
    ///         the places people come in and go out by; failing that, the nearest free one with any open floor beside it.
    ///         The same raid gives the same place.
    /// </summary>
    private bool TryPlaceConsole(
        Entity<MapGridComponent> grid,
        KsRaidMapComponent raidMapComponent,
        KsRaidOverrideComponent overrideComponent,
        out EntityUid consoleUid,
        out EntityCoordinates front)
    {
        consoleUid = default;
        front = default;

        var centre = KsRaidTileSystem.FindCentre(raidMapComponent);
        var tiles = _raidTileSystem.ClassifyTiles(grid);
        var best = new ConsoleChoice();

        foreach (var tile in raidMapComponent.Distance.Keys)
        {
            if (!IsConsoleCandidate(tile, centre, tiles, raidMapComponent, overrideComponent))
                continue;

            ConsiderFronts(ref best, tile, centre, tiles, raidMapComponent);
        }

        if (best.Tile is not { } consoleTile)
            return false;

        var coordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, consoleTile);
        consoleUid = SpawnAtPosition(overrideComponent.Console, coordinates);

        // Its front is south; turned so the open floor is in front of it.
        var facing = best.Front - consoleTile;
        _transformSystem.SetLocalRotation(consoleUid, new Vector2(facing.X, facing.Y).GetDir().ToAngle());

        front = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, best.Front);
        return true;
    }

    /// <summary>
    ///     A free tile within the search radius that is not an entrance or exit tile and has no door beside it.
    /// </summary>
    private static bool IsConsoleCandidate(
        Vector2i tile,
        Vector2i centre,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        KsRaidMapComponent raidMapComponent,
        KsRaidOverrideComponent overrideComponent)
    {
        var offset = tile - centre;
        if (tile == centre
            || Math.Max(Math.Abs(offset.X), Math.Abs(offset.Y)) > overrideComponent.ConsoleSearchRadius
            || KsRaidTileSystem.GetFlags(tiles, tile) != KsRaidTileFlags.Free
            || raidMapComponent.InsertionTiles.Contains(tile)
            || raidMapComponent.ExtractionTiles.Contains(tile))
            return false;

        foreach (var neighbour in KsRaidTileSystem.Neighbours)
        {
            if ((KsRaidTileSystem.GetFlags(tiles, tile + neighbour) & KsRaidTileFlags.Door) != 0)
                return false;
        }

        return true;
    }

    /// <summary>
    ///     Tries each open neighbour of a candidate tile as its front, keeping the best choice so far.
    /// </summary>
    private static void ConsiderFronts(
        ref ConsoleChoice best,
        Vector2i tile,
        Vector2i centre,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        KsRaidMapComponent raidMapComponent)
    {
        var offset = tile - centre;
        var distance = offset.X * offset.X + offset.Y * offset.Y;
        foreach (var direction in KsRaidTileSystem.Neighbours)
        {
            var frontTile = tile + direction;
            if (KsRaidTileSystem.GetFlags(tiles, frontTile) != KsRaidTileFlags.Free || !raidMapComponent.Distance.ContainsKey(frontTile))
                continue;

            var walled = (KsRaidTileSystem.GetFlags(tiles, tile - direction) & KsRaidTileFlags.Blocked) != 0;
            var better = best.Tile == null
                || walled && !best.Walled
                || walled == best.Walled && (distance < best.Distance
                    || distance == best.Distance && Content.Shared._KS14.Procedural.KsTileOrder.Compare(tile, best.Tile.Value) < 0);

            if (!better)
                continue;

            best = new ConsoleChoice { Tile = tile, Front = frontTile, Walled = walled, Distance = distance };
        }
    }

    private struct ConsoleChoice
    {
        public Vector2i? Tile;
        public Vector2i Front;
        public bool Walled;
        public int Distance = int.MaxValue;

        public ConsoleChoice()
        {
        }
    }

    /// <summary>
    ///     A contractor at the console, none of the crew near it, stops the override.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnAbortRequested(Entity<KsRaidResonatorControlComponent> entity, ref KsRaidResonatorAbortRequestedEvent args)
    {
        if (TryGetMap(entity.Owner, out var map))
            Abort(map, AbortReason.Stopped);
    }

    /// <summary>
    ///     The console is defended while any of the crew stands within <see cref="KsRaidOverrideComponent.DefenseRange"/> of it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnCanAbort(Entity<KsRaidResonatorControlComponent> entity, ref KsRaidResonatorCanAbortEvent args)
    {
        if (!TryGetMap(entity.Owner, out var map)
            || !_overrideQuery.TryComp(map.Comp.RuleUid, out var overrideComponent))
            return;

        if (HasCrewWithin(map.Comp, entity.Owner, overrideComponent.DefenseRange))
            args.Cancelled = true;
    }
}
