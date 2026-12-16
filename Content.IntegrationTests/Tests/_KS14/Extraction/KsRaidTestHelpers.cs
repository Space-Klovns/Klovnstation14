#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Pair;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Security;
using Content.Server.GameTicking;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Server.Procedural;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Power.Bus;
using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Input;
using Content.Shared.Light.Components;
using Content.Shared.Physics;
using Content.Shared.Procedural;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

public static class KsRaidTestHelpers
{
    /// <summary>
    ///     Client ticks run after a click while the server stands still: a client predicts only a few ticks past the
    ///         last state it has, so what it shows by then is its own prediction.
    /// </summary>
    public const int ClientOnlyTicks = 3;

    /// <summary>
    ///     Runs ticks until <paramref name="condition"/> holds on the server, for at most <paramref name="capSeconds"/>
    ///         of game time.
    /// </summary>
    public static async Task RunUntil(TestPair pair, Func<bool> condition, float capSeconds)
    {
        var capTicks = SecondsToTicks(pair, capSeconds);
        for (var tick = 0; tick < capTicks; tick++)
        {
            var done = false;
            await pair.Server.WaitPost(() => done = condition());
            if (done)
                return;

            await pair.RunTicksSync(1);
        }
    }

    public static EntityUid? MapOf(IEntityManager entityManager, EntityUid uid)
    {
        return entityManager.GetComponent<TransformComponent>(uid).MapUid;
    }

    /// <summary>
    ///     What one raid attempt does before it places anything: generates the theme's dungeon from
    ///         <paramref name="seed"/> on a new map and lays it out with the same seed. <paramref name="check"/> runs on
    ///         the server thread with whether the layout was built, why not, the raid map and the dungeons; then the map
    ///         is deleted. Fails the test if generation takes more than <paramref name="maxTicks"/> ticks. Returns the
    ///         ticks the dungeon took and the milliseconds the layout took, all on one tick. <paramref name="check"/>
    ///         runs off the test's thread, so what it writes to <see cref="TestContext.Out"/> is lost: collect it.
    /// </summary>
    public static async Task<(int Ticks, double LayoutMilliseconds)> LayOutTheme(
        TestPair pair,
        KsRaidThemePrototype theme,
        int seed,
        int maxTicks,
        Action<bool, string?, Entity<KsRaidMapComponent>, List<Dungeon>> check)
    {
        var server = pair.Server;
        var entityManager = server.EntMan;
        var (mapUid, gridComponent, dungeons, ticks) = await GenerateDungeon(pair, theme, seed, maxTicks);

        var layoutMilliseconds = 0.0;
        await server.WaitAssertion(() =>
        {
            var raidMapComponent = entityManager.EnsureComponent<KsRaidMapComponent>(mapUid);
            var rooms = dungeons.SelectMany(dungeon => dungeon.Rooms).ToList();
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var built = entityManager.System<KsRaidLayoutSystem>().TryBuildLayout(
                (mapUid, raidMapComponent),
                (mapUid, gridComponent!),
                rooms,
                theme,
                new System.Random(seed),
                out var failure,
                core: KsRaidLayoutSystem.FlattenCore(dungeons),
                sectors: KsRaidLayoutSystem.FlattenSectors(dungeons));
            layoutMilliseconds = stopwatch.Elapsed.TotalMilliseconds;

            try
            {
                check(built, failure, (mapUid, raidMapComponent), dungeons);
            }
            finally
            {
                entityManager.DeleteEntity(mapUid);
            }
        });

        return (ticks, layoutMilliseconds);
    }

    /// <summary>
    ///     Generates the theme's dungeon from <paramref name="seed"/> on a new map whose grid is the map itself, over as
    ///         many ticks as it takes. Fails the test if that is more than <paramref name="maxTicks"/>. The caller
    ///         deletes the map.
    /// </summary>
    public static async Task<(EntityUid MapUid, MapGridComponent Grid, List<Dungeon> Dungeons, int Ticks)> GenerateDungeon(
        TestPair pair,
        KsRaidThemePrototype theme,
        int seed,
        int maxTicks)
    {
        var server = pair.Server;
        var entityManager = server.EntMan;
        var mapSystem = entityManager.System<SharedMapSystem>();

        var mapUid = EntityUid.Invalid;
        MapGridComponent? gridComponent = null;
        Task<List<Dungeon>>? task = null;

        await server.WaitPost(() =>
        {
            mapUid = mapSystem.CreateMap(out _, runMapInit: false);
            gridComponent = entityManager.EnsureComponent<MapGridComponent>(mapUid);
            var config = entityManager.System<KsRaidGenerationSystem>().GetDungeonConfig(theme);
            task = entityManager.System<DungeonSystem>().GenerateDungeonAsync(config, mapUid, gridComponent, Vector2i.Zero, seed);
        });

        var ticks = 0;
        for (; ticks < maxTicks && !task!.IsCompleted; ticks++)
        {
            await pair.RunTicksSync(1);
        }

        Assert.That(task!.IsCompleted, Is.True, $"{theme.ID} seed {seed}: the dungeon was not generated in {maxTicks} ticks");
        return (mapUid, gridComponent!, await task, ticks);
    }

    private static readonly Vector2i[] WalkOffsets = [Vector2i.Up, Vector2i.Down, Vector2i.Left, Vector2i.Right];

    /// <summary>
    ///     Steps by foot from the nearest of <paramref name="sources"/> over the tiles a raid map's layout found it can
    ///         be walked on (<see cref="KsRaidMapComponent.Distance"/>'s), four ways.
    /// </summary>
    public static Dictionary<Vector2i, int> WalkOver(KsRaidMapComponent raidMapComponent, IEnumerable<Vector2i> sources)
    {
        var walk = new Dictionary<Vector2i, int>();
        var queue = new Queue<Vector2i>();
        foreach (var source in sources)
        {
            if (walk.TryAdd(source, 0))
                queue.Enqueue(source);
        }

        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in WalkOffsets)
            {
                var next = tile + offset;
                if (raidMapComponent.Distance.ContainsKey(next) && walk.TryAdd(next, walk[tile] + 1))
                    queue.Enqueue(next);
            }
        }

        return walk;
    }

    /// <summary>
    ///     Straight-line distance from a tile's centre to the nearest point of a box of tiles (exclusive of its right
    ///         and top).
    /// </summary>
    public static float DistanceToBox(Vector2i tile, Box2i box)
    {
        var x = tile.X + 0.5f;
        var y = tile.Y + 0.5f;
        var dx = MathF.Max(MathF.Max(box.Left - x, x - box.Right), 0f);
        var dy = MathF.Max(MathF.Max(box.Bottom - y, y - box.Top), 0f);
        return MathF.Sqrt(dx * dx + dy * dy);
    }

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

    /// <summary>
    ///     The themes a rule's raids draw from, each once, by id.
    /// </summary>
    public static List<KsRaidThemePrototype> GetRuleThemes(TestPair pair, EntProtoId ruleId)
    {
        var server = pair.Server;
        Assert.That(server.ProtoMan.Index(ruleId).TryGetComponent<KsExtractionRuleComponent>(out var ruleComponent, server.EntMan.ComponentFactory), Is.True);
        var themes = new List<KsRaidThemePrototype>();
        foreach (var raidEntry in ruleComponent!.Raids)
        {
            foreach (var themeId in raidEntry.Themes)
            {
                var theme = server.ProtoMan.Index(themeId);
                if (!themes.Contains(theme))
                    themes.Add(theme);
            }
        }

        themes.Sort((first, second) => string.CompareOrdinal(first.ID, second.ID));
        return themes;
    }

    /// <summary>
    ///     Replaces a started rule's raids with one of each theme and seed given, ten minutes each, whatever its
    ///         prototype lists. The rule's own systems alone write its raids; the list is reached by reflection, as a
    ///         test of someone else's data has no other way to reshape it.
    /// </summary>
    public static async Task ReplaceRaids(TestPair pair, EntityUid ruleUid, IReadOnlyList<(KsRaidThemePrototype Theme, int Seed)> raidsToMake)
    {
        await pair.Server.WaitPost(() =>
        {
            var rule = pair.Server.EntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
            var raids = (List<KsRaidEntry>) typeof(KsExtractionRuleComponent).GetField(nameof(KsExtractionRuleComponent.Raids))!.GetValue(rule)!;
            raids.Clear();
            foreach (var (theme, seed) in raidsToMake)
            {
                raids.Add(new KsRaidEntry { Duration = TimeSpan.FromMinutes(10), Themes = [theme.ID], Seed = seed });
            }
        });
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

    /// <summary>
    ///     A use of <paramref name="targetUid"/> (a server uid) by the player, through the client's input system as a
    ///         click goes.
    /// </summary>
    public static async Task ClientActivate(TestPair pair, EntityUid targetUid)
    {
        var serverEntMan = pair.Server.ResolveDependency<IEntityManager>();
        var clientEntMan = pair.Client.ResolveDependency<IEntityManager>();
        var clientTiming = pair.Client.ResolveDependency<IGameTiming>();
        var netCoordinates = serverEntMan.GetNetCoordinates(serverEntMan.GetComponent<TransformComponent>(targetUid).Coordinates);
        // Pressed and let go: a key still down takes no second press.
        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            await pair.Client.WaitPost(() =>
            {
                var inputManager = pair.Client.ResolveDependency<IInputManager>();
                var function = ContentKeyFunctions.ActivateItemInWorld;
                var message = new ClientFullInputCmdMessage(clientTiming.CurTick, clientTiming.TickFraction,
                    inputManager.NetworkBindMap.KeyFunctionID(function))
                {
                    State = state,
                    Coordinates = clientEntMan.GetCoordinates(netCoordinates),
                    Uid = pair.ToClientUid(targetUid),
                };

                clientEntMan.System<InputSystem>().HandleInputCommand(pair.Client.ResolveDependency<IPlayerManager>().LocalSession,
                    function, message);
            });
        }
    }
}
