#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.NPC.Components;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Systems;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.NPC;
using Content.Shared.Light.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Light;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Under a grid's roof (<see cref="ImplicitRoofComponent"/>, as a raid's) the light is the roof's colour, however
///         bright the map's ambient light is out in the open: what NPCs read a target's light as, and so whether an NPC that
///         needs light to see notices a hostile lit by nothing else. The map is lit white throughout, so a roof that was
///         ignored would light everything.
/// </summary>
public sealed class KsNpcRoofLightTest : GameTest
{
    public override PoolSettings PoolSettings => new() { ServerLightTree = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsRoofLightTestTarget

- type: entity
  id: KsRoofLightTestLamp
  components:
  - type: PointLight
    radius: 4
    energy: 5

# Needs light to see a hostile from afar, as a raid's NPCs without night vision do.
- type: entity
  parent: KsSquadTestMobLoner
  id: KsRoofLightTestNeedsLight
  components:
  - type: NpcPerception
    minimumLightLevel: 0.1
    proximityRange: 1

# Control: sees in the dark.
- type: entity
  parent: KsRoofLightTestNeedsLight
  id: KsRoofLightTestSeesInTheDark
  components:
  - type: NpcDarkVision
";

    // Test-only ids: instance fields, as the YAML linter checks only static ones.
    private readonly EntProtoId _target = "KsRoofLightTestTarget";
    private readonly EntProtoId _lamp = "KsRoofLightTestLamp";
    private readonly EntProtoId _needsLight = "KsRoofLightTestNeedsLight";
    private readonly EntProtoId _seesInTheDark = "KsRoofLightTestSeesInTheDark";
    private readonly EntProtoId _hostile = NanoTrasenMob;

    /// <summary>
    ///     The same spot reads as lit as the roof's colour says, and as unlit under a black roof, whatever the map's ambient.
    /// </summary>
    [Test]
    public async Task TestLightUnderARoofIsTheRoofsColour()
    {
        await OverrideCVar(Side.Server, KsCCVars.NpcLightDetection, true);
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default, targetUid = default;

        await Server.WaitPost(() =>
        {
            SEntMan.EnsureComponent<MapLightComponent>(map.MapUid).AmbientLightColor = Color.White;
            gridUid = MakeGrid(SEntMan, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-3, -3), new Vector2i(3, 3)).Owner;
            targetUid = SpawnAt(SEntMan, _target, gridUid, 0, 0);
        });

        await Server.WaitAssertion(() =>
        {
            var light = SEntMan.System<NpcLightDetectionSystem>();
            var roofComponent = SEntMan.GetComponent<ImplicitRoofComponent>(gridUid);

            float LevelUnder(Color roofColor)
            {
                roofComponent.Color = roofColor;
                SEntMan.RemoveComponent<NpcLightLevelCacheComponent>(targetUid); // a level is cached a tick
                return light.GetLightLevel(targetUid);
            }

            Assert.Multiple(() =>
            {
                Assert.That(LevelUnder(new Color(0.2f, 0.2f, 0.2f)), Is.EqualTo(0.2f).Within(0.01f), "lit as the roof's colour is");
                Assert.That(LevelUnder(new Color(0.035f, 0.035f, 0.035f)), Is.EqualTo(0.035f).Within(0.01f), "the raid's roof light");
                Assert.That(LevelUnder(Color.Black), Is.LessThan(0.005f), "under a black roof, unlit");
            });
        });
    }

    /// <summary>
    ///     A hostile under a dim roof and lit by nothing else is not noticed from afar by an NPC that needs light; one by a
    ///         lamp is. An NPC that sees in the dark notices both.
    /// </summary>
    [Test]
    public async Task TestNeedsLightNpcDoesNotNoticeAHostileLitOnlyByTheRoof()
    {
        await OverrideCVar(Side.Server, KsCCVars.NpcLightDetection, true);
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid darkHostileUid = default, litHostileUid = default, needsLightUid = default, seesInTheDarkUid = default;

        await Server.WaitPost(() =>
        {
            SEntMan.EnsureComponent<MapLightComponent>(map.MapUid).AmbientLightColor = Color.White;
            var gridUid = MakeGrid(SEntMan, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-10, -10), new Vector2i(30, 20)).Owner;
            SEntMan.GetComponent<ImplicitRoofComponent>(gridUid).Color = new Color(0.035f, 0.035f, 0.035f);

            SEntMan.SpawnEntity(_lamp, new EntityCoordinates(gridUid, new Vector2(11.5f, 9f)));
            litHostileUid = SEntMan.SpawnEntity(_hostile, new EntityCoordinates(gridUid, new Vector2(11.5f, 8.5f)));
            darkHostileUid = SEntMan.SpawnEntity(_hostile, new EntityCoordinates(gridUid, new Vector2(15.5f, 0.5f)));
            needsLightUid = SEntMan.SpawnEntity(_needsLight, new EntityCoordinates(gridUid, new Vector2(7.5f, 3.5f)));
            seesInTheDarkUid = SEntMan.SpawnEntity(_seesInTheDark, new EntityCoordinates(gridUid, new Vector2(7.5f, 5.5f)));
        });

        await Pair.RunTicksSync(10);

        // Asleep, so only UpdateNow moves their perception along.
        await Server.WaitPost(() =>
        {
            SEntMan.System<NPCSystem>().SleepNPC(needsLightUid);
            SEntMan.System<NPCSystem>().SleepNPC(seesInTheDarkUid);
            SEntMan.System<NpcPerceptionSystem>().RefreshDarkVision(seesInTheDarkUid);
        });

        await Server.WaitAssertion(() =>
        {
            var perception = SEntMan.System<NpcPerceptionSystem>();
            var light = SEntMan.System<NpcLightDetectionSystem>();

            bool Sees(EntityUid observer, EntityUid target)
            {
                perception.ForgetContact(observer, target);
                perception.UpdateNow(observer);
                return perception.TryGetContact(observer, target, out var contact) && contact.State == NpcContactState.Visible;
            }

            Assert.That(light.GetLightLevel(darkHostileUid), Is.LessThan(0.1f), "setup: the roof's light is below what the NPC needs");
            Assert.That(light.GetLightLevel(litHostileUid), Is.GreaterThan(0.1f), "setup: the lamp lights the other");

            Assert.Multiple(() =>
            {
                Assert.That(Sees(needsLightUid, darkHostileUid), Is.False, "a hostile in the roof's light only is not noticed");
                Assert.That(Sees(needsLightUid, litHostileUid), Is.True, "a hostile by a lamp is");
                Assert.That(Sees(seesInTheDarkUid, darkHostileUid), Is.True, "control: one that sees in the dark notices the roof-lit hostile");
                Assert.That(Sees(seesInTheDarkUid, litHostileUid), Is.True, "control: and the lamp-lit one");
            });
        });
    }
}
