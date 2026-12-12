#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Security;
using Content.Server.GameTicking;
using Content.Server.Power.Components;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.FieldGenerator;
using Content.Shared.Doors.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The security fixtures of a generated raid (mechanism test, <see cref="KsRaidTestPrototypes"/>' guarded themes on
///         the cored test dungeon): every connector guarded at its outer door, with forcefield pairs that can be
///         reached from both sides and that link up; the fixtures and what the population spawns never share a tile, and
///         no fixture stands where it must not; cutting the plant drops all of them and switching it back restores
///         them; passage gates stand only in zones whose theme asks for them.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidSecuritySystem))]
public sealed partial class KsRaidSecurityTest : GameTest
{
    private readonly EntProtoId _shieldedRule = KsRaidTestPrototypes.Ids.ShieldedRuleId;
    private readonly EntProtoId _gatedRule = KsRaidTestPrototypes.Ids.GatedRuleId;
    private readonly EntProtoId _npc = KsRaidTestPrototypes.Ids.NpcAId;
    private readonly EntProtoId _loot = KsRaidTestPrototypes.Ids.LootId;

    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private const float GenerationCapSeconds = 120f;
    private const int SettleTicks = 10;

    private async Task<EntityUid> WaitForRaid(EntityUid ruleUid)
    {
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        await Server.WaitPost(() => KsRaidTestHelpers.SleepNpcs(Pair, raidMapUid));
        await Pair.RunTicksSync(SettleTicks);
        return raidMapUid;
    }

    private async Task EndRaid(EntityUid ruleUid)
    {
        await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
        await Pair.RunTicksSync(1);
    }

    private Vector2i TileOf(KsRaidMapComponent raidMap, EntityUid uid)
    {
        var grid = SComp<MapGridComponent>(raidMap.GridUid);
        return SEntMan.System<SharedMapSystem>().TileIndicesFor(raidMap.GridUid, grid, SComp<TransformComponent>(uid).Coordinates);
    }

    private bool HasPower(EntityUid uid)
    {
        Assert.That(SEntMan.TryGetComponent<ApcPowerReceiverComponent>(uid, out var receiverComponent), Is.True, "a fixture should be a power receiver");
        return !receiverComponent!.NeedsPower || receiverComponent.NetworkLoad.ReceivingPower > 0f;
    }

    /// <summary>
    ///     Runs <paramref name="check"/> on each raid map of the rule in turn, each opened and ended, then ends the rule
    ///         (a second extraction rule is refused while one runs).
    /// </summary>
    private async Task ForEachRaid(EntProtoId rule, Action<EntityUid, KsRaidMapComponent, KsRaidSecurityComponent> check)
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, rule);
        var raids = SComp<KsExtractionRuleComponent>(ruleUid).Raids.Count;
        for (var raid = 0; raid < raids; raid++)
        {
            var raidMapUid = await WaitForRaid(ruleUid);
            await Server.WaitAssertion(() => check(raidMapUid, SComp<KsRaidMapComponent>(raidMapUid), SComp<KsRaidSecurityComponent>(raidMapUid)));
            await EndRaid(ruleUid);
        }

        await Server.WaitPost(() => Server.System<GameTicker>().EndGameRule(ruleUid));
    }

    [Test]
    public async Task EveryConnectorIsGuardedAtItsOuterDoorAndEveryPairCanBeReachedFromBothSides()
    {
        var pairs = 0;
        await ForEachRaid(_shieldedRule, (raidMapUid, raidMap, security) =>
        {
            Assert.That(raidMap.Connectors, Is.Not.Empty, "precondition: the cored raid has connector rooms");
            for (var index = 0; index < raidMap.Connectors.Count; index++)
            {
                var connector = raidMap.Connectors[index];
                var room = raidMap.Rooms[connector.Room];
                var guards = security.Fixtures.Where(fixture => fixture.Connector == index).ToList();
                Assert.That(guards, Has.Count.EqualTo(1), $"connector {index} should have exactly one guard");

                var guard = guards[0];
                Assert.That(guard.Tiles, Is.SubsetOf(room.Tiles), "a guard should stand inside the connector room");
                if (guard.Kind == KsRaidSecurityKind.ConnectorGate)
                {
                    Assert.That(Math.Abs(guard.Tiles[0].X - connector.OuterDoor.X) + Math.Abs(guard.Tiles[0].Y - connector.OuterDoor.Y), Is.EqualTo(1), "a gate should stand on the tile just inside the outer door");
                    Assert.That(TileOf(raidMap, guard.Entities[0]), Is.EqualTo(guard.Tiles[0]), "the gate should stand on its tile");
                    continue;
                }

                pairs++;
                Assert.That(guard.Kind, Is.EqualTo(KsRaidSecurityKind.ConnectorForcefield));
                var row = guard.Tiles;
                var first = guard.Entities[0];
                var second = guard.Entities[1];
                var firstComponent = SComp<KsFieldGeneratorComponent>(first);
                Assert.That(TileOf(raidMap, first), Is.EqualTo(row[0]), "a generator should stand on each end of the row");
                Assert.That(TileOf(raidMap, second), Is.EqualTo(row[^1]), "a generator should stand on each end of the row");
                Assert.That(row.Count - 1, Is.LessThanOrEqualTo(firstComponent.Range), "the pair should be within the generators' range");
                Assert.That(firstComponent.LinkedGeneratorUid, Is.EqualTo(second), "the generators should face each other and have linked");
                Assert.That(SComp<KsFieldGeneratorComponent>(second).LinkedGeneratorUid, Is.EqualTo(first), "the generators should face each other and have linked");

                var fieldTiles = firstComponent.FieldUids.Select(uid => TileOf(raidMap, uid)).ToList();
                Assert.That(fieldTiles, Is.EquivalentTo(row), "the field should cover the whole row, generators' tiles included");

                // Past the row on each side of each end, the way a player comes up to a generator.
                var along = row[1] - row[0];
                var across = new Vector2i(along.Y, along.X);
                foreach (var end in new[] { row[0], row[^1] })
                {
                    foreach (var side in new[] { end + across, end - across })
                    {
                        Assert.That(room.Tiles, Does.Contain(side), "each generator should have floor on both sides of the field");
                        Assert.That(raidMap.Distance, Does.ContainKey(side), "that floor should be reachable");
                    }
                }
            }
        });

        Assert.That(pairs, Is.GreaterThan(0), "precondition: no forcefield pair was placed on any of the raids, so none was checked");
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task NothingStandsWhereItMustNotAndThePopulationKeepsOffTheFixtures(bool shielded)
    {
        var spawned = 0;
        var fixtures = 0;
        await ForEachRaid(shielded ? _shieldedRule : _gatedRule, (raidMapUid, raidMap, security) =>
        {
            var theme = SProtoMan.Index(raidMap.Theme);
            var power = SComp<KsRaidPowerComponent>(raidMapUid);
            var banned = new HashSet<Vector2i>(raidMap.InsertionTiles);
            banned.UnionWith(raidMap.ExtractionTiles);
            banned.UnionWith(power.PlantTiles);

            var doorTiles = new HashSet<Vector2i>();
            var doorQuery = SEntMan.AllEntityQueryEnumerator<DoorComponent, TransformComponent>();
            while (doorQuery.MoveNext(out var doorUid, out _, out var doorTransform))
            {
                if (doorTransform.MapUid == raidMapUid)
                    doorTiles.Add(TileOf(raidMap, doorUid));
            }

            foreach (var fixture in security.Fixtures)
            {
                fixtures++;
                Assert.That(fixture.Tiles.Intersect(banned), Is.Empty, "a fixture should not stand on an insertion, extraction or plant tile");
                Assert.That(fixture.Tiles.Intersect(doorTiles), Is.Empty, "a fixture should not stand on a door");
                Assert.That(security.ReservedTiles, Is.SupersetOf(fixture.Tiles), "every fixture tile should be kept from the population");

                if (fixture.Kind != KsRaidSecurityKind.PassageGate)
                    continue;

                var safeDistance = theme.Zones[fixture.Zone].PassageSecurity!.SafeDistance;
                Assert.That(raidMap.Distance[fixture.Tiles[0]], Is.GreaterThanOrEqualTo(safeDistance), "a passage gate should stand clear of the insertions");
            }

            var populationQuery = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
            while (populationQuery.MoveNext(out var uid, out var metaDataComponent, out var transformComponent))
            {
                if (transformComponent.MapUid != raidMapUid
                    || (metaDataComponent.EntityPrototype?.ID != _npc.Id && metaDataComponent.EntityPrototype?.ID != _loot.Id))
                {
                    continue;
                }

                spawned++;
                Assert.That(security.ReservedTiles, Does.Not.Contain(TileOf(raidMap, uid)), "the population should not stand on a fixture or its field");
            }
        });

        Assert.That(fixtures, Is.GreaterThan(0), "precondition: no fixture was placed on any of the raids");
        Assert.That(spawned, Is.GreaterThan(0), "precondition: the population spawned nothing, so nothing was checked");
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task CuttingThePlantDropsEveryFixtureAndSwitchingItBackRestoresThem(bool shielded)
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, shielded ? _shieldedRule : _gatedRule);
        var raidMapUid = await WaitForRaid(ruleUid);
        var powerSystem = Server.System<KsRaidPowerSystem>();

        List<KsRaidSecurityFixture> fixtures = new();
        await Server.WaitPost(() => fixtures = SComp<KsRaidSecurityComponent>(raidMapUid).Fixtures.ToList());
        var kind = shielded ? KsRaidSecurityKind.ConnectorForcefield : KsRaidSecurityKind.ConnectorGate;
        fixtures = fixtures.Where(fixture => fixture.Kind == kind).ToList();
        Assert.That(fixtures, Is.Not.Empty, $"precondition: the raid has {kind} fixtures");

        foreach (var on in new[] { false, true })
        {
            await Server.WaitPost(() => Assert.That(powerSystem.TrySwitchPower(raidMapUid, on), Is.True, "the generator should be there to switch"));
            await Pair.RunTicksSync(SettleTicks);

            var state = on ? "back on" : "cut";
            await Server.WaitAssertion(() =>
            {
                foreach (var fixture in fixtures)
                {
                    foreach (var uid in fixture.Entities)
                    {
                        Assert.That(HasPower(uid), Is.EqualTo(on), $"a fixture should have power exactly while the plant is on, the plant being {state}");
                    }

                    if (!shielded)
                        continue;

                    foreach (var uid in fixture.Entities)
                    {
                        Assert.That(SComp<KsFieldGeneratorComponent>(uid).FieldUids.Count > 0, Is.EqualTo(on), $"a pair should hold its field exactly while the plant is on, the plant being {state}");
                    }
                }

                if (shielded)
                {
                    var fieldQuery = SEntMan.AllEntityQueryEnumerator<KsGeneratedFieldComponent, TransformComponent>();
                    var fields = 0;
                    while (fieldQuery.MoveNext(out _, out _, out var transformComponent))
                    {
                        fields += transformComponent.MapUid == raidMapUid ? 1 : 0;
                    }

                    Assert.That(fields > 0, Is.EqualTo(on), $"forcefield entities should exist exactly while the plant is on, the plant being {state}");
                }
            });
        }

        await EndRaid(ruleUid);
    }

    [Test]
    public async Task OnlyAZoneWhoseThemeAsksForThemGetsPassageGates()
    {
        var gates = 0;
        await ForEachRaid(_gatedRule, (raidMapUid, raidMap, security) =>
        {
            var roomTiles = raidMap.Rooms.SelectMany(room => room.Tiles).ToHashSet();
            var theme = SProtoMan.Index(raidMap.Theme);
            foreach (var fixture in security.Fixtures.Where(fixture => fixture.Kind == KsRaidSecurityKind.PassageGate))
            {
                gates++;
                Assert.That(theme.Zones[fixture.Zone].PassageSecurity, Is.Not.Null, "a passage gate should stand only in a zone whose theme asks for them");
                Assert.That(roomTiles, Does.Not.Contain(fixture.Tiles[0]), "a passage gate should stand outside every room");
            }
        });

        Assert.That(gates, Is.GreaterThan(0), "precondition: the zone that asks for passage gates got none, on any raid");

        // The same dungeon, a theme without the block: no passage gates at all.
        await ForEachRaid(_shieldedRule, (raidMapUid, raidMap, security) =>
        {
            Assert.That(security.Fixtures.Select(fixture => fixture.Kind), Does.Not.Contain(KsRaidSecurityKind.PassageGate), "a theme with no passage block should get no passage gates");
        });
    }
}
