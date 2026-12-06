#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.Ghost.Roles.Components;
using Content.Shared.NPC;
using Content.Shared._KS14.Extraction;
using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared._KS14.Extraction.Themes;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     What a raid map is filled with when it opens: NPCs and loot by zone, none near an insertion, all on tiles
///         that can be walked to and stood on, and no more NPCs than the theme allows. Mechanism tests, on the test
///         themes; the walking distances are measured here again, independently of the layout system.
/// </summary>
[TestFixture]
[TestOf(typeof(Content.Server._KS14.Extraction.Population.KsRaidPopulationSystem))]
public sealed class KsRaidPopulationTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.PopulatedRuleId;
    private readonly EntProtoId _cappedRule = KsRaidTestPrototypes.Ids.CappedRuleId;
    private readonly EntProtoId _crowdedRule = KsRaidTestPrototypes.Ids.CrowdedRuleId;
    private readonly EntProtoId _perRaidRule = KsRaidTestPrototypes.Ids.PerRaidRuleId;
    private readonly ProtoId<KsRaidThemePrototype> _perRaidTheme = KsRaidTestPrototypes.Ids.PerRaidThemeId;
    private readonly ProtoId<KsRaidThemePrototype> _theme = KsRaidTestPrototypes.Ids.PopulatedThemeId;
    private readonly ProtoId<KsRaidThemePrototype> _cappedTheme = KsRaidTestPrototypes.Ids.CappedThemeId;
    private readonly EntProtoId _unplaceableCappedRule = KsRaidTestPrototypes.Ids.UnplaceableCappedRuleId;
    private readonly ProtoId<KsRaidThemePrototype> _unplaceableCappedTheme = KsRaidTestPrototypes.Ids.UnplaceableCappedThemeId;
    private readonly EntProtoId _npcA = KsRaidTestPrototypes.Ids.NpcAId;
    private readonly EntProtoId _npcB = KsRaidTestPrototypes.Ids.NpcBId;
    private readonly EntProtoId _loot = KsRaidTestPrototypes.Ids.LootId;

    private const float GenerationCapSeconds = 120f;

    private static readonly Vector2i[] Neighbours = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    /// <summary>
    ///     What the population left on one raid map, by prototype.
    /// </summary>
    private sealed record Placed(EntityUid Uid, string Prototype, Vector2i Tile);

    [Test]
    public async Task SafeRadiusIsEmpty()
    {
        var theme = SProtoMan.Index(_theme);
        var seen = 0;

        await ForEachRaid(_rule, raidMap =>
        {
            var walked = WalkFrom(raidMap.Owner, raidMap.Comp.InsertionTiles);

            foreach (var placed in GetPlaced(raidMap.Owner))
            {
                seen++;
                Assert.That(walked.TryGetValue(placed.Tile, out var steps), Is.True, $"{placed.Prototype} at {placed.Tile} cannot be walked to");
                Assert.That(steps, Is.GreaterThan(theme.NpcSafeDistance),
                    $"{placed.Prototype} at {placed.Tile} is {steps} steps from the nearest insertion, inside the safe radius of {theme.NpcSafeDistance}");
            }
        });

        Assert.That(seen, Is.Positive, "nothing was placed on any raid map, so nothing was checked");
    }

    [Test]
    public async Task ZonesDrawFromTheirTables()
    {
        var theme = SProtoMan.Index(_theme);
        var zoneOfA = ZoneHolding(theme, _npcA);
        var zoneOfB = ZoneHolding(theme, _npcB);
        var zoneOfLoot = ZoneWithLoot(theme);

        var seenA = 0;
        var seenB = 0;
        var seenLoot = 0;

        await ForEachRaid(_rule, raidMap =>
        {
            foreach (var placed in GetPlaced(raidMap.Owner))
            {
                var room = raidMap.Comp.Rooms.Find(candidate => candidate.Tiles.Contains(placed.Tile));
                Assert.That(room, Is.Not.Null, $"{placed.Prototype} at {placed.Tile} is not in any room");

                if (placed.Prototype == _npcA.Id)
                {
                    seenA++;
                    Assert.That(room!.Zone, Is.EqualTo(zoneOfA), $"{placed.Prototype} at {placed.Tile} is in a room of zone {room.Zone}");
                }
                else if (placed.Prototype == _npcB.Id)
                {
                    seenB++;
                    Assert.That(room!.Zone, Is.EqualTo(zoneOfB), $"{placed.Prototype} at {placed.Tile} is in a room of zone {room.Zone}");
                }
                else if (placed.Prototype == _loot.Id)
                {
                    seenLoot++;
                    Assert.That(room!.Zone, Is.EqualTo(zoneOfLoot), $"{placed.Prototype} at {placed.Tile} is in a room of zone {room.Zone}");
                }
            }
        });

        if (seenA == 0 || seenB == 0 || seenLoot == 0)
            Assert.Inconclusive($"the raids had no room in some zone (A {seenA}, B {seenB}, loot {seenLoot}), so the zones were not compared");
    }

    [Test]
    public async Task SpawnsAreReachableFreeAndRoleless()
    {
        var turfSystem = Server.System<TurfSystem>();
        var seen = 0;

        await ForEachRaid(_rule, raidMap =>
        {
            var walked = WalkFrom(raidMap.Owner, raidMap.Comp.InsertionTiles);
            var gridUid = raidMap.Comp.GridUid;
            var gridComponent = SEntMan.GetComponent<MapGridComponent>(gridUid);
            var npcTiles = new HashSet<Vector2i>();

            foreach (var placed in GetPlaced(raidMap.Owner))
            {
                seen++;
                Assert.That(walked.ContainsKey(placed.Tile), Is.True, $"{placed.Prototype} at {placed.Tile} cannot be walked to from an insertion");
                Assert.That(raidMap.Comp.InsertionTiles, Does.Not.Contain(placed.Tile), $"{placed.Prototype} stands on an insertion");
                Assert.That(raidMap.Comp.ExtractionTiles, Does.Not.Contain(placed.Tile), $"{placed.Prototype} stands on an extraction tile");
                Assert.That(turfSystem.IsTileBlocked(gridUid, placed.Tile, CollisionGroup.MobMask, grid: gridComponent), Is.False,
                    $"{placed.Prototype} was put on {placed.Tile}, which something blocks");

                if (placed.Prototype != _loot.Id)
                    Assert.That(npcTiles.Add(placed.Tile), Is.True, $"two NPCs were put on {placed.Tile}");
            }

            var ghostRoles = SEntMan.AllEntityQueryEnumerator<GhostRoleComponent, TransformComponent>();
            while (ghostRoles.MoveNext(out var uid, out _, out var transformComponent))
            {
                Assert.That(transformComponent.MapUid, Is.Not.EqualTo(raidMap.Owner), $"{SEntMan.ToPrettyString(uid)} on the raid map still offers a ghost role");
            }

            var takeovers = SEntMan.AllEntityQueryEnumerator<GhostTakeoverAvailableComponent, TransformComponent>();
            while (takeovers.MoveNext(out var uid, out _, out var transformComponent))
            {
                Assert.That(transformComponent.MapUid, Is.Not.EqualTo(raidMap.Owner), $"{SEntMan.ToPrettyString(uid)} on the raid map still offers a ghost takeover");
            }
        });

        Assert.That(seen, Is.Positive, "nothing was placed on any raid map, so nothing was checked");
    }

    [Test]
    public async Task NpcsAreAwakeWhenTheRaidOpens()
    {
        var seen = 0;

        await ForEachRaid(_rule, raidMap =>
        {
            foreach (var placed in GetPlaced(raidMap.Owner))
            {
                if (placed.Prototype == _loot.Id)
                    continue;

                seen++;
                Assert.That(SEntMan.HasComponent<ActiveNPCComponent>(placed.Uid), Is.True, $"{placed.Prototype} at {placed.Tile} is asleep");
            }
        });

        Assert.That(seen, Is.Positive, "no NPC was placed on any raid map, so none was checked");
    }

    [Test]
    public async Task InsertionAndExtractionTilesStayEmpty()
    {
        var seen = 0;

        await ForEachRaid(_crowdedRule, raidMap =>
        {
            foreach (var placed in GetPlaced(raidMap.Owner))
            {
                seen++;
                Assert.That(raidMap.Comp.InsertionTiles, Does.Not.Contain(placed.Tile), $"{placed.Prototype} was put on an insertion tile");
                Assert.That(raidMap.Comp.ExtractionTiles, Does.Not.Contain(placed.Tile), $"{placed.Prototype} was put on an extraction tile");
            }
        });

        Assert.That(seen, Is.GreaterThan(50), "a theme that fills every free tile should have placed a crowd");
    }

    [Test]
    public async Task NpcCapHolds()
    {
        var theme = SProtoMan.Index(_cappedTheme);
        var seen = 0;

        await ForEachRaid(_cappedRule, raidMap =>
        {
            foreach (var placed in GetPlaced(raidMap.Owner))
            {
                if (placed.Prototype == _npcA.Id)
                    seen++;
            }
        });

        Assert.That(seen, Is.EqualTo(theme.MaxNpcs), "a raid with budget to spare should be filled up to the cap and no further");
    }

    /// <summary>
    ///     An entry capped per raid that no room can afford keeps no places under the NPC cap: the rest fill it.
    /// </summary>
    [Test]
    public async Task UnplaceableCappedEntryHoldsNoPlaces()
    {
        var theme = SProtoMan.Index(_unplaceableCappedTheme);
        var zone = theme.Zones[ZoneHolding(theme, _npcB)];
        Assert.That(zone.Npcs.Exists(entry => entry.Entity == _npcB && entry.MaxPerRaid > 0 && entry.Cost > zone.NpcBudgetPerRoom), Is.True,
            $"setup: {theme.ID} caps {_npcB} per raid at a cost no room of its zone can pay");

        var seenA = 0;
        await ForEachRaid(_unplaceableCappedRule, raidMap =>
        {
            foreach (var placed in GetPlaced(raidMap.Owner))
            {
                if (placed.Prototype == _npcA.Id)
                    seenA++;

                Assert.That(placed.Prototype, Is.Not.EqualTo(_npcB.Id), "an entry no room can afford was placed");
            }
        });

        Assert.That(seenA, Is.EqualTo(theme.MaxNpcs), "the NPC cap was not filled: places were kept for an entry that can never be placed");
    }

    [Test]
    public async Task EntryCappedPerRaidIsPlacedOnceAndNotCrowdedOut()
    {
        var perRaidTheme = SProtoMan.Index(_perRaidTheme);
        var maxPerRaidA = 0;
        foreach (var zone in perRaidTheme.Zones)
        {
            foreach (var entry in zone.Npcs)
            {
                if (entry.Entity == _npcA && entry.MaxPerRaid is { } max)
                    maxPerRaidA += max;
            }
        }

        Assert.That(maxPerRaidA, Is.Positive, $"setup: {_perRaidTheme} caps {_npcA} per raid");

        var seenA = 0;
        var seenB = 0;

        await ForEachRaid(_perRaidRule, raidMap =>
        {
            var a = 0;
            var b = 0;
            foreach (var placed in GetPlaced(raidMap.Owner))
            {
                if (placed.Prototype == _npcA.Id)
                    a++;
                else if (placed.Prototype == _npcB.Id)
                    b++;
            }

            // The inner zone's budget would place A in every one of its rooms; the outer zone's would fill the cap.
            Assert.That(a, Is.EqualTo(maxPerRaidA), "an entry capped per raid is placed up to its cap, and no more");
            Assert.That(b, Is.GreaterThan(0));
            seenA += a;
            seenB += b;
        });

        Assert.That(seenA, Is.Positive);
        Assert.That(seenB, Is.Positive);
    }

    private static int ZoneWithLoot(KsRaidThemePrototype theme)
    {
        var zone = theme.Zones.FindIndex(candidate => candidate.Loot != null);
        Assert.That(zone, Is.Not.Negative, $"no zone of {theme.ID} has a loot table");
        return zone;
    }

    private static int ZoneHolding(KsRaidThemePrototype theme, EntProtoId npc)
    {
        for (var zone = 0; zone < theme.Zones.Count; zone++)
        {
            if (theme.Zones[zone].Npcs.Exists(entry => entry.Entity == npc))
                return zone;
        }

        Assert.Fail($"no zone of {theme.ID} holds {npc}");
        return -1;
    }

    /// <summary>
    ///     Everything of the test population's prototypes on the map, with the tile it stands on.
    /// </summary>
    private List<Placed> GetPlaced(EntityUid mapUid)
    {
        var mapSystem = Server.System<SharedMapSystem>();
        var gridUid = SEntMan.GetComponent<KsRaidMapComponent>(mapUid).GridUid;
        var gridComponent = SEntMan.GetComponent<MapGridComponent>(gridUid);
        var placed = new List<Placed>();

        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var metaDataComponent, out var transformComponent))
        {
            if (transformComponent.MapUid != mapUid || metaDataComponent.EntityPrototype?.ID is not { } prototype)
                continue;

            if (prototype != _npcA.Id && prototype != _npcB.Id && prototype != _loot.Id)
                continue;

            placed.Add(new Placed(uid, prototype, mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates)));
        }

        return placed;
    }

    /// <summary>
    ///     Runs a rule and calls <paramref name="check"/> on the map of each of its raids as it opens.
    /// </summary>
    private async Task ForEachRaid(EntProtoId ruleId, Action<Entity<KsRaidMapComponent>> check)
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, ruleId);
        var raids = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).Raids.Count;

        for (var raid = 0; raid < raids; raid++)
        {
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

            await Server.WaitAssertion(() =>
            {
                var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
                Assert.That(rule.RaidIndex, Is.EqualTo(raid));

                var mapUid = rule.RaidMapUid!.Value;
                check((mapUid, SEntMan.GetComponent<KsRaidMapComponent>(mapUid)));

                Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, rule));
            });

            await Pair.RunTicksSync(1);
        }
    }

    /// <summary>
    ///     Steps by foot from the nearest source over floor where nothing anchored stops a walking mob, doors and
    ///         climbables excepted.
    /// </summary>
    private Dictionary<Vector2i, int> WalkFrom(EntityUid mapUid, List<Vector2i> sources)
    {
        var mapSystem = Server.System<SharedMapSystem>();
        var gridUid = SEntMan.GetComponent<KsRaidMapComponent>(mapUid).GridUid;
        var grid = SEntMan.GetComponent<MapGridComponent>(gridUid);

        bool CanStand(Vector2i tile)
        {
            if (!mapSystem.TryGetTileRef(gridUid, grid, tile, out var tileRef) || tileRef.Tile.IsEmpty)
                return false;

            var anchored = mapSystem.GetAnchoredEntities(gridUid, grid, tile);
            while (anchored.MoveNext(out var anchoredUid))
            {
                if (SEntMan.TryGetComponent<PhysicsComponent>(anchoredUid, out var physicsComponent)
                    && physicsComponent.CanCollide
                    && physicsComponent.Hard
                    && (physicsComponent.CollisionLayer & (int) CollisionGroup.MobMask) != 0
                    && !SEntMan.HasComponent<DoorComponent>(anchoredUid)
                    && !SEntMan.HasComponent<ClimbableComponent>(anchoredUid))
                {
                    return false;
                }
            }

            return true;
        }

        var walked = new Dictionary<Vector2i, int>();
        var queue = new Queue<Vector2i>();
        foreach (var source in sources)
        {
            if (walked.TryAdd(source, 0))
                queue.Enqueue(source);
        }

        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in Neighbours)
            {
                var next = tile + offset;
                if (!walked.ContainsKey(next) && CanStand(next))
                {
                    walked[next] = walked[tile] + 1;
                    queue.Enqueue(next);
                }
            }
        }

        return walked;
    }
}
