#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Systems;
using Content.Server.Light.Components;
using Content.Server.Power.Components;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Extraction;
using Content.Shared.EntityTable;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared._KS14.Extraction.Themes;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;
using PointLightComponent = Robust.Server.GameObjects.PointLightComponent;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The dim bus lights along a raid's corridors. Mechanism, on test data: a powered raid has them along its
///         corridors at about the zone's spacing and none in the core or inside a room, and they go dark with the
///         plant and come back with it. Content: the module's corridor lights read dark enough midway between two
///         neighbours that the raid NT paramilitary's minimum light level is not met there, and lit enough beside one that
///         it is (without the module, ignored).
/// </summary>
[TestFixture]
public sealed class KsRaidCorridorLightTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true, ServerLightTree = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsTestRaidBusLight
  id: KsTestRaidCorridorBusLight

- type: entityTable
  id: KsTestRaidCorridorLights
  table: !type:AllSelector
    children:
    - id: KsTestRaidCorridorBusLight

- type: ksRaidTheme
  id: KsTestRaidThemeCorridorLit
  dungeon: KsTestRaidConfigPowered
  requireCore: true
  insertionCount: 2
  extractionCount: 1
  minExtractionDistance: 2
  minReachableRooms: 3
  npcSafeDistance: 0
  power:
    generator: KsTestBusGenerator
    injector: KsTestBusInjector
    cable: CableApcExtension
  zones:
  - maxDistanceFraction: 0.5
    corridorLights: KsTestRaidCorridorLights
    corridorLightSpacing: 6
  - corridorLights: KsTestRaidCorridorLights
    corridorLightSpacing: 6
  - powered: true

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleCorridorLit
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    collapseGrace: 1
    purgeDamage:
      types:
        Blunt: 50
    purgeDamageInterval: 0.25
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidThemeCorridorLit
";

    private readonly EntProtoId _rule = "KsTestExtractionRuleCorridorLit";
    private readonly ProtoId<KsRaidThemePrototype> _theme = "KsTestRaidThemeCorridorLit";
    private readonly EntProtoId _corridorLight = "KsTestRaidCorridorBusLight";

    // Module data, by id: the test is ignored where it is missing.
    private readonly ProtoId<EntityTablePrototype> _redTable = "KsRaidCorridorLightsRed";
    private readonly ProtoId<EntityTablePrototype> _sodiumTable = "KsRaidCorridorLightsSodium";
    private readonly ProtoId<RandomHumanoidSettingsPrototype> _ntPerception = "KsRaidOperativeNtArmedPistol";

    private const float GenerationCapSeconds = 120f;
    private const int SettleTicks = 10;

    /// <summary>
    ///     Something with a power receiver has power while it needs none (the bus's doing) or some reaches it over a cable.
    /// </summary>
    private bool IsOn(EntityUid uid)
    {
        return SEntMan.TryGetComponent<ApcPowerReceiverComponent>(uid, out var receiverComponent)
            ? !receiverComponent.NeedsPower || receiverComponent.NetworkLoad.ReceivingPower > 0f
            : SComp<PointLightComponent>(uid).Enabled;
    }

    /// <summary>
    ///     Lights along the corridors only, spaced as the zone says (never closer, and each with a neighbour within a few
    ///         spacings), and all dark with the plant switched off, lit again with it on.
    /// </summary>
    [Test]
    public async Task TestLightsStandAlongCorridorsAndGoOutWithThePlant()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        await Server.WaitPost(() => KsRaidTestHelpers.SleepNpcs(Pair, raidMapUid));
        await Pair.RunTicksSync(SettleTicks);

        var spacing = 0;
        var lights = new List<EntityUid>();

        await Server.WaitAssertion(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
            var theme = SProtoMan.Index(raidMap.Theme);
            spacing = theme.Zones.Where(zone => zone.CorridorLights != null).Min(zone => zone.CorridorLightSpacing);
            var grid = SComp<MapGridComponent>(raidMap.GridUid);
            var mapSystem = SEntMan.System<SharedMapSystem>();

            var roomTiles = new HashSet<Vector2i>(raidMap.Rooms.SelectMany(room => room.Tiles));
            var tiles = new List<Vector2i>();

            var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var metaDataComponent, out var transformComponent))
            {
                if (transformComponent.MapUid != raidMapUid || metaDataComponent.EntityPrototype?.ID != _corridorLight.Id)
                    continue;

                lights.Add(uid);
                tiles.Add(mapSystem.TileIndicesFor(raidMap.GridUid, grid, transformComponent.Coordinates));
            }

            Assert.That(lights, Is.Not.Empty, "the corridors should have lights");

            foreach (var tile in tiles)
            {
                Assert.That(roomTiles, Does.Not.Contain(tile), $"no light should be inside a room ({tile})");
                Assert.That(raidMap.CoreBounds is { } core && core.ContainsTile(tile), Is.False, $"no light should be in the core ({tile})");
            }

            var nearest = new List<int>();
            for (var i = 0; i < tiles.Count; i++)
            {
                var nearestDistance = int.MaxValue;
                for (var j = 0; j < tiles.Count; j++)
                {
                    if (i == j)
                        continue;

                    var distance = Math.Max(Math.Abs(tiles[i].X - tiles[j].X), Math.Abs(tiles[i].Y - tiles[j].Y));
                    Assert.That(distance, Is.GreaterThanOrEqualTo(spacing), $"lights at {tiles[i]} and {tiles[j]} are closer than the spacing");
                    nearestDistance = Math.Min(nearestDistance, distance);
                }

                nearest.Add(nearestDistance);
            }

            // Along a corridor the next light is about a spacing on; a few stand apart where the corridor turns away.
            nearest.Sort();
            Assert.That(nearest[nearest.Count / 2], Is.LessThanOrEqualTo(spacing * 3), "most lights should have a neighbour about a spacing away");
        });

        var powerSystem = Server.System<KsRaidPowerSystem>();
        foreach (var on in new[] { false, true })
        {
            await Server.WaitPost(() => Assert.That(powerSystem.TrySwitchPower(raidMapUid, on), Is.True, "the generator should be there to switch"));
            await Pair.RunTicksSync(SettleTicks);
            await Server.WaitAssertion(() =>
            {
                Assert.That(lights.All(uid => IsOn(uid) == on), Is.True, $"every corridor light should be {(on ? "lit" : "dark")} with the power {(on ? "back on" : "off")}");
            });
        }

        await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
        await Pair.RunTicksSync(1);
    }

    /// <summary>
    ///     Two of the module's corridor lights at the least spacing a theme gives them, on a map with no ambient light: midway
    ///         between them is darker than the raid NT paramilitary's minimum light level, so a player there is not seen
    ///         from afar; a tile from one is lit at least that much, so the corridor can be read.
    /// </summary>
    [Test]
    public async Task TestCorridorLightsLeaveTheMidSpanBelowTheGarrisonsMinimum()
    {
        await OverrideCVar(Side.Server, KsCCVars.NpcLightDetection, true);

        if (!SProtoMan.TryIndex(_ntPerception, out var settings)
            || settings.Components is not { } components
            || !components.TryGetValue("NpcPerception", out var entry)
            || entry.Component is not NpcPerceptionComponent perception)
        {
            Assert.Ignore("the raid NT paramilitary's perception is module data and the module is not here.");
            return;
        }

        var minimumLightLevel = perception.MinimumLightLevel;
        var tableSystem = SEntMan.System<EntityTableSystem>();
        var themes = SProtoMan.EnumeratePrototypes<KsRaidThemePrototype>().ToList();
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var lightDetection = SEntMan.System<NpcLightDetectionSystem>();
        var map = await Pair.CreateTestMap();
        var measured = 0;

        foreach (var tableId in new[] { _sodiumTable, _redTable })
        {
            if (!SProtoMan.TryIndex(tableId, out var table))
                continue;

            // The least spacing: where the lights overlap most.
            var spacings = themes
                .SelectMany(theme => theme.Zones)
                .Where(zone => zone.CorridorLights == tableId)
                .Select(zone => zone.CorridorLightSpacing)
                .ToList();
            if (spacings.Count == 0)
                continue;

            var spacing = spacings.Min();
            var prototypes = tableSystem.GetSpawns(table, new System.Random(1)).ToList();
            Assert.That(prototypes, Is.Not.Empty, $"{tableId} should spawn a light");

            EntityUid gridUid = default;
            var midLevel = 0f;
            var nearLevel = 0f;

            await Server.WaitPost(() =>
            {
                gridUid = MakeGrid(SEntMan, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-10, -10), new Vector2i(spacing + 10, 10)).Owner;
                var pointLightSystem = SEntMan.System<SharedPointLightSystem>();
                var poweredLightSystem = SEntMan.System<SharedPoweredLightSystem>();

                foreach (var x in new[] { 0.5f, 0.5f + spacing })
                {
                    foreach (var prototype in prototypes)
                    {
                        var lightUid = SEntMan.SpawnEntity(prototype, new EntityCoordinates(gridUid, new Vector2(x, 0.5f)));

                        // Lit by hand: no power network here to light it. A fitting takes its light from its tube
                        // only when it shines, so it is shone with the tube's light, as power would.
                        SEntMan.RemoveComponent<LitOnPoweredComponent>(lightUid);
                        if (SEntMan.TryGetComponent<PoweredLightComponent>(lightUid, out var fitting)
                            && fitting.LightBulbContainer.ContainedEntity is { } tubeUid)
                            poweredLightSystem.UpdateLightWithBulb((lightUid, fitting), (tubeUid, null), enabled: true);
                        else
                            pointLightSystem.SetEnabled(lightUid, true);
                    }
                }
            });

            await Pair.RunTicksSync(SettleTicks);

            await Server.WaitPost(() =>
            {
                var mid = SEntMan.SpawnEntity(null, new EntityCoordinates(gridUid, new Vector2(0.5f + spacing / 2f, 0.5f)));
                var near = SEntMan.SpawnEntity(null, new EntityCoordinates(gridUid, new Vector2(1.5f, 0.5f)));
                midLevel = lightDetection.GetLightLevel(mid);
                nearLevel = lightDetection.GetLightLevel(near);
            });

            TestContext.Out.WriteLine($"{tableId}: spacing {spacing}, mid-span {midLevel:0.000}, a tile from a light {nearLevel:0.000}, garrison minimum {minimumLightLevel:0.000}");

            Assert.Multiple(() =>
            {
                Assert.That(midLevel, Is.LessThan(minimumLightLevel), $"{tableId}: midway between two lights {spacing} tiles apart should be too dark to be seen from afar");
                Assert.That(nearLevel, Is.GreaterThanOrEqualTo(minimumLightLevel), $"{tableId}: a tile from a light should be lit enough to read");
            });

            measured++;
        }

        if (measured == 0)
            Assert.Ignore("no theme lights its corridors with the module's tables; the module is not here.");
    }
}
