#nullable enable
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Light;
using Content.Server._KS14.NPC.Systems;
using Content.Server.Light.EntitySystems;
using Content.Shared.Light.Components;
using Content.Shared.Storage.EntitySystems;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Light;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Raid NPCs carrying a flashlight: it goes on where the NPC finds it hard to see, by the light where it stands
///         without its own, and off where it is lit. The rules beyond the light are in <see cref="KsNpcFlashlightRulesTest"/>.
/// </summary>
public sealed class KsNpcFlashlightTest : KsNpcFlashlightTestBase
{
    [TestPrototypes]
    private const string ConePrototypes = @"
- type: entity
  id: KsFlashlightTestConeLight
  components:
  - type: PointLight
    radius: 6
    energy: 5
    lightMask: ConeSingle
    autoRot: true

- type: entity
  id: KsFlashlightTestDimLamp
  components:
  - type: PointLight
    radius: 10
    energy: 1
";

    private readonly EntProtoId _coneLight = "KsFlashlightTestConeLight";
    private readonly EntProtoId _dimLamp = "KsFlashlightTestDimLamp";
    private readonly EntProtoId _backpack = "ClothingBackpack";
    private readonly ProtoId<LightMaskPrototype> _coneMask = "ConeSingle";

    /// <summary>
    ///     The point <see cref="KsLightMaskBlindSpot"/> names gets nothing from the light, by the engine's own
    ///         maths, however the light is turned; the point opposite it, in front of the light, is lit.
    /// </summary>
    [Test]
    public async Task TestBlindSpotIsUnlitByItsOwnLight()
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var prototypeManager = server.ResolveDependency<IPrototypeManager>();
        var map = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var transformSystem = entManager.System<SharedTransformSystem>();
            var lightLevelSystem = entManager.System<LightLevelSystem>();
            var lightEntity = entManager.SpawnEntity(_coneLight, map.MapCoords);
            var lightComponent = entManager.GetComponent<PointLightComponent>(lightEntity);
            var mask = prototypeManager.Index(_coneMask);
            var lightPosition = transformSystem.GetMapCoordinates(lightEntity);

            for (var turn = 0; turn < 8; turn++)
            {
                var rotation = Angle.FromDegrees(turn * 45);
                transformSystem.SetWorldRotation(lightEntity, rotation);

                Assert.That(KsLightMaskBlindSpot.TryGetDirection(lightComponent, mask, rotation, out var direction),
                    $"a single cone leaves a direction unreached (turned {rotation.Degrees} degrees)");

                var behind = lightPosition.Offset(direction.ToWorldVec() * 0.3f);
                var ahead = lightPosition.Offset(-direction.ToWorldVec() * 0.3f);
                Assert.That(lightLevelSystem.CalculateLightLevel(behind), Is.EqualTo(0f),
                    $"the blind spot should be unlit (turned {rotation.Degrees} degrees)");
                Assert.That(lightLevelSystem.CalculateLightLevel(ahead), Is.GreaterThan(0f),
                    $"the point opposite it should be lit, or the test proves nothing (turned {rotation.Degrees} degrees)");
            }
        });
    }

    /// <summary>
    ///     An NPC in the dark switches on the light it put in its pocket.
    /// </summary>
    [Test]
    public async Task TestSwitchesOnInTheDark()
    {
        var scene = await SetUp();

        await WaitForLightOn(scene);
        await Pair.Server.WaitAssertion(() =>
            Assert.That(scene.Flashlight.LightUid, Is.EqualTo(scene.LightUid), "the pocketed light should be the one it uses"));
    }

    /// <summary>
    ///     Its own light, lighting the floor around it, does not count as the place being lit: it stays on.
    /// </summary>
    [Test]
    public async Task TestStaysOnInTheDarkWithItsOwnLight()
    {
        var scene = await SetUp();
        await WaitForLightOn(scene);

        var flashlightComponent = scene.Flashlight;
        await AssertStays(scene,
            () => scene.LightOn,
            flashlightComponent.MinOnTime + flashlightComponent.CheckInterval * 4,
            "its own light should not switch it off again");
    }

    /// <summary>
    ///     Beside a lamp, it never lights up: the control for the dark tests.
    /// </summary>
    [Test]
    public async Task TestStaysOffBesideALamp()
    {
        var scene = await SetUp(equip: false);
        await Pair.Server.WaitPost(() => SpawnNear(scene, TestLamp, 0, 0));
        await Equip(scene, scene.LightUid, PocketSlot);

        await AssertStays(scene, () => !scene.LightOn, SettleTime(scene.Flashlight), "a lit NPC should leave its light off");
    }

    /// <summary>
    ///     Lit up in the dark, then a lamp comes on beside it: its light goes off.
    /// </summary>
    [Test]
    public async Task TestSwitchesOffWhenLit()
    {
        var scene = await SetUp();
        await WaitForLightOn(scene);
        await Pair.Server.WaitPost(() => SpawnNear(scene, TestLamp, 0, 0));

        await RunUntil(scene, () => !scene.LightOn, SettleTime(scene.Flashlight) * 2, "a lamp beside it should switch its light off");
    }

    /// <summary>
    ///     Where the light lands between the level that switches it on and the one that switches it off, it leaves the
    ///         light as it was, whichever way that is.
    /// </summary>
    [Test]
    public async Task TestNoSwitchBetweenLevels()
    {
        var scene = await SetUp(equip: false);

        await Pair.Server.WaitAssertion(() =>
        {
            var lightDetectionSystem = scene.EntManager.System<NpcLightDetectionSystem>();
            var transformSystem = scene.EntManager.System<SharedTransformSystem>();
            var npcPoint = transformSystem.GetMapCoordinates(scene.NpcUid);
            var lampUid = SpawnNear(scene, _dimLamp, 3, 0);

            // Tuned to land halfway between the two levels: light scales with the lamp's energy.
            var level = lightDetectionSystem.GetLightLevel(npcPoint);
            Assert.That(level, Is.GreaterThan(0f), "the dim lamp should reach the NPC");
            var onBelowLevel = scene.OnBelowLevel;
            var offAboveLevel = onBelowLevel * scene.Flashlight.OffAboveFactor;
            scene.EntManager.System<PointLightSystem>().SetEnergy(lampUid, (onBelowLevel + offAboveLevel) / 2f / level);

            Assert.That(lightDetectionSystem.GetLightLevel(npcPoint), Is.InRange(onBelowLevel, offAboveLevel),
                "the lamp should light the NPC between the two levels, or the test proves nothing");
        });

        await Equip(scene, scene.LightUid, PocketSlot);
        await AssertStays(scene, () => !scene.LightOn, SettleTime(scene.Flashlight), "starting off, it should stay off");

        await Pair.Server.WaitPost(() => scene.EntManager.System<HandheldLightSystem>()
            .TurnOn(scene.NpcUid, (scene.LightUid, scene.EntManager.GetComponent<HandheldLightComponent>(scene.LightUid))));
        await AssertStays(scene, () => scene.LightOn, SettleTime(scene.Flashlight), "starting on, it should stay on");
    }

    /// <summary>
    ///     A light in its backpack is never used: the server would count it lit, players would not see it.
    /// </summary>
    [Test]
    public async Task TestIgnoresLightInStorage()
    {
        var scene = await SetUp(equip: false);
        var backpackUid = EntityUid.Invalid;

        await Pair.Server.WaitPost(() =>
        {
            backpackUid = SpawnNear(scene, _backpack, 0, 0);
            Assert.That(scene.EntManager.System<SharedStorageSystem>().Insert(backpackUid, scene.LightUid, out _, playSound: false));
        });
        await Equip(scene, backpackUid, "back");

        await AssertStays(scene, () => !scene.LightOn, SettleTime(scene.Flashlight), "a light in a bag should stay off");
        await Pair.Server.WaitAssertion(() => Assert.That(scene.Flashlight.LightUid, Is.Null, "a light in a bag should not be its light"));
    }

    /// <summary>
    ///     An NPC that sees in the dark never needs its light.
    /// </summary>
    [Test]
    public async Task TestNoLightWithDarkVision()
    {
        var scene = await SetUp(equip: false);
        var gogglesUid = EntityUid.Invalid;

        await Pair.Server.WaitPost(() => gogglesUid = SpawnNear(scene, TestGoggles, 0, 0));
        await Equip(scene, gogglesUid, "eyes");
        await Equip(scene, scene.LightUid, PocketSlot);

        await AssertStays(scene, () => !scene.LightOn, SettleTime(scene.Flashlight), "an NPC that sees in the dark should leave its light off");
    }
}
