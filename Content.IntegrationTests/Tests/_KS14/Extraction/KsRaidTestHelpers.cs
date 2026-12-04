#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Pair;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Security;
using Content.Server.GameTicking;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.Power.Bus;
using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Light.Components;
using Content.Shared.Physics;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

public static class KsRaidTestHelpers
{
    /// <summary>
    ///     Puts every NPC on the map to sleep. Armed NPCs of opposed factions shoot each other through a collapse, and
    ///         a bullet whose shooter is deleted with the map logs an error that tests of other things must not fail on.
    ///         Call it on the server thread.
    /// </summary>
    public static void SleepNpcs(TestPair pair, EntityUid mapUid)
    {
        var entMan = pair.Server.EntMan;
        var npcSystem = pair.Server.System<NPCSystem>();
        var sleepers = new List<Entity<HTNComponent>>();
        var query = entMan.AllEntityQueryEnumerator<HTNComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var htnComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == mapUid)
                sleepers.Add((uid, htnComponent));
        }

        foreach (var (uid, htnComponent) in sleepers)
        {
            npcSystem.SleepNPC(uid, component: htnComponent);
        }
    }

    /// <summary>
    ///     Starts the rule, as a preset does.
    /// </summary>
    public static async Task<EntityUid> StartRule(TestPair pair, EntProtoId ruleId)
    {
        EntityUid ruleUid = default;
        await pair.Server.WaitPost(() =>
        {
            Assert.That(pair.Server.System<GameTicker>().StartGameRule(ruleId, out ruleUid), Is.True, "the extraction rule should start");
        });

        return ruleUid;
    }

    /// <summary>
    ///     Runs ticks until the rule is in <paramref name="phase"/>, for at most <paramref name="capSeconds"/> of game
    ///         time. Fails, saying which phase it was waiting for and where the rule was instead, if the cap is hit.
    /// </summary>
    public static async Task WaitForPhase(TestPair pair, EntityUid ruleUid, KsRaidPhase phase, float capSeconds)
    {
        var tickRate = (float) pair.Server.ResolveDependency<IGameTiming>().TickRate;
        var capTicks = (int) (capSeconds * tickRate);

        for (var tick = 0; tick < capTicks; tick++)
        {
            if (GetPhase(pair, ruleUid) == phase)
                return;

            await pair.RunTicksSync(1);
        }

        Assert.Fail($"the rule never reached {phase} within {capSeconds} s, it was in {GetPhase(pair, ruleUid)}");
    }

    public static int SecondsToTicks(TestPair pair, float seconds)
    {
        return (int) (seconds * (float) pair.Server.ResolveDependency<IGameTiming>().TickRate);
    }

    public static KsRaidPhase GetPhase(TestPair pair, EntityUid ruleUid)
    {
        return pair.Server.EntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).Phase;
    }

    private static readonly Vector2i[] Neighbours = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    /// <summary>
    ///     What keeps a player out of the core of a raid map: a connector door that is not a door, or one that cannot
    ///         be walked to, or a core room that cannot, walking from the insertions with every security gate and
    ///         field taken as open. Empty for a map without a core. Call it on the server thread.
    /// </summary>
    public static List<string> FindCoreAccessProblems(TestPair pair, EntityUid mapUid)
    {
        var entMan = pair.Server.EntMan;
        var mapSystem = pair.Server.System<SharedMapSystem>();
        var raidMap = entMan.GetComponent<KsRaidMapComponent>(mapUid);
        var gridUid = raidMap.GridUid;
        var grid = entMan.GetComponent<MapGridComponent>(gridUid);
        var problems = new List<string>();

        if (raidMap.CoreBounds == null)
            return problems;

        // Gates and the fields between them are open here: the guards are not what this is about.
        var open = entMan.TryGetComponent<KsRaidSecurityComponent>(mapUid, out var securityComponent)
            ? securityComponent.ReservedTiles
            : new HashSet<Vector2i>();

        string Describe(Vector2i tile)
        {
            var names = new List<string>();
            var anchored = mapSystem.GetAnchoredEntities(gridUid, grid, tile);
            while (anchored.MoveNext(out var anchoredUid))
            {
                names.Add(entMan.GetComponent<MetaDataComponent>(anchoredUid.Value).EntityPrototype?.ID ?? "?");
            }

            var floor = mapSystem.TryGetTileRef(gridUid, grid, tile, out var tileRef) && !tileRef.Tile.IsEmpty;
            return $"{tile} ({(floor ? "floor" : "no floor")}: {string.Join(", ", names)})";
        }

        bool HasDoor(Vector2i tile)
        {
            var anchored = mapSystem.GetAnchoredEntities(gridUid, grid, tile);
            while (anchored.MoveNext(out var anchoredUid))
            {
                if (entMan.HasComponent<DoorComponent>(anchoredUid))
                    return true;
            }

            return false;
        }

        bool CanPass(Vector2i tile)
        {
            if (!mapSystem.TryGetTileRef(gridUid, grid, tile, out var tileRef) || tileRef.Tile.IsEmpty)
                return false;

            if (open.Contains(tile))
                return true;

            var anchored = mapSystem.GetAnchoredEntities(gridUid, grid, tile);
            while (anchored.MoveNext(out var anchoredUid))
            {
                if (entMan.TryGetComponent<PhysicsComponent>(anchoredUid, out var physicsComponent)
                    && physicsComponent.CanCollide
                    && physicsComponent.Hard
                    && (physicsComponent.CollisionLayer & (int) CollisionGroup.MobMask) != 0
                    && !entMan.HasComponent<DoorComponent>(anchoredUid)
                    && !entMan.HasComponent<ClimbableComponent>(anchoredUid))
                {
                    return false;
                }
            }

            return true;
        }

        var walked = new HashSet<Vector2i>(raidMap.InsertionTiles);
        var queue = new Queue<Vector2i>(raidMap.InsertionTiles);
        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in Neighbours)
            {
                var next = tile + offset;
                if (!walked.Contains(next) && CanPass(next))
                {
                    walked.Add(next);
                    queue.Enqueue(next);
                }
            }
        }

        if (raidMap.Connectors.Count == 0)
            problems.Add("the map has a core and no connector");

        foreach (var connector in raidMap.Connectors)
        {
            foreach (var (door, which) in new[] { (connector.OuterDoor, "outer"), (connector.InnerDoor, "inner") })
            {
                if (!HasDoor(door))
                    problems.Add($"connector room {connector.Room}: its {which} door tile holds no door: {Describe(door)}");
                else if (!walked.Contains(door))
                    problems.Add($"connector room {connector.Room}: its {which} door at {door} cannot be walked to from an insertion");
            }
        }

        for (var roomIndex = 0; roomIndex < raidMap.Rooms.Count; roomIndex++)
        {
            var room = raidMap.Rooms[roomIndex];
            if (room.Role == KsRaidRoomRole.Core && !room.Tiles.Any(walked.Contains))
                problems.Add($"core room {roomIndex} at {room.Bounds} cannot be walked to from an insertion");
        }

        return problems;
    }

    /// <summary>
    ///     The rooms of zones the theme powers that have no light the power bus feeds, on their tiles or the ring of
    ///         walls around them: dark while the power is up. Call it on the server thread.
    /// </summary>
    public static List<string> FindUnlitPoweredRooms(TestPair pair, EntityUid mapUid)
    {
        var entMan = pair.Server.EntMan;
        var mapSystem = pair.Server.System<SharedMapSystem>();
        var raidMap = entMan.GetComponent<KsRaidMapComponent>(mapUid);
        var theme = pair.Server.ProtoMan.Index(raidMap.Theme);
        var gridUid = raidMap.GridUid;
        var grid = entMan.GetComponent<MapGridComponent>(gridUid);
        var unlit = new List<string>();

        for (var roomIndex = 0; roomIndex < raidMap.Rooms.Count; roomIndex++)
        {
            var room = raidMap.Rooms[roomIndex];
            if (room.Zone < 0 || room.Zone >= theme.Zones.Count || !theme.Zones[room.Zone].Powered)
                continue;

            var lit = false;
            for (var x = room.Bounds.Left - 1; x <= room.Bounds.Right + 1 && !lit; x++)
            {
                for (var y = room.Bounds.Bottom - 1; y <= room.Bounds.Top + 1 && !lit; y++)
                {
                    var anchored = mapSystem.GetAnchoredEntities(gridUid, grid, new Vector2i(x, y));
                    while (anchored.MoveNext(out var anchoredUid))
                    {
                        if (entMan.HasComponent<PoweredLightComponent>(anchoredUid) && entMan.HasComponent<KsPowerBusLoadComponent>(anchoredUid))
                        {
                            lit = true;
                            break;
                        }
                    }
                }
            }

            if (!lit)
                unlit.Add($"room {roomIndex} at {room.Bounds} ({room.Role}, zone {room.Zone})");
        }

        return unlit;
    }
}
