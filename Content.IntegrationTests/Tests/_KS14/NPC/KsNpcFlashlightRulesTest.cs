#nullable enable
using System.Numerics;
using Content.Server._KS14.Light;
using Content.Server._KS14.NPC.Hiding;
using Content.Server._KS14.NPC.Perception;
using Content.Shared._KS14.NPC;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Raid NPCs carrying a flashlight: the rules beyond the light where it stands (hiding, idling, fighting, a dead
///         cell), and what the light is for: seeing a hostile in the dark.
/// </summary>
public sealed class KsNpcFlashlightRulesTest : KsNpcFlashlightTestBase
{
    /// <summary>
    ///     Lit up in the dark, then hiding: its light goes off, as an ambush waits dark.
    /// </summary>
    [Test]
    public async Task TestOffWhenHiding()
    {
        var scene = await SetUp();
        await WaitForLightOn(scene);
        await Pair.Server.WaitPost(() => scene.EntManager.AddComponent<NpcHidingComponent>(scene.NpcUid));

        await RunUntil(scene, () => !scene.LightOn, SettleTime(scene.Flashlight) * 2, "a hiding NPC should switch its light off");
    }

    /// <summary>
    ///     Standing still in the dark with nothing in mind, it stays dark; walking, it lights up; standing still again, it
    ///         goes dark once it has been idle long enough.
    /// </summary>
    [Test]
    public async Task TestIdleStaysDarkMovingLightsUp()
    {
        var scene = await SetUp(IdleOffNpc);
        var flashlightComponent = scene.Flashlight;
        var physicsSystem = scene.EntManager.System<SharedPhysicsSystem>();
        var walkingVelocity = new Vector2(flashlightComponent.ActiveSpeed * 2f, 0f);

        await AssertStays(scene, () => !scene.LightOn, SettleTime(flashlightComponent), "an idle NPC should stay dark");

        await RunUntil(scene,
            () => scene.LightOn,
            SettleTime(flashlightComponent) * 2,
            "a walking NPC should light up",
            eachCheck: () => physicsSystem.SetLinearVelocity(scene.NpcUid, walkingVelocity));

        await Pair.Server.WaitPost(() => physicsSystem.SetLinearVelocity(scene.NpcUid, Vector2.Zero));
        await RunUntil(scene,
            () => !scene.LightOn,
            flashlightComponent.IdleTime + SettleTime(flashlightComponent) * 2,
            "stopped again, it should go dark once idle");
    }

    /// <summary>
    ///     Lit up in the dark, then in a fight, then a lamp comes on: with <see cref="KsNpcFlashlightCombatRule.Keep"/> it
    ///         keeps its light on; with <see cref="KsNpcFlashlightCombatRule.Free"/> (the control) the lamp switches it off.
    /// </summary>
    [TestCase(KeepNpc, true)]
    [TestCase(TestNpc, false)]
    public async Task TestKeepsStateInCombat(string npcPrototype, bool staysOn)
    {
        var scene = await SetUp(npcPrototype);
        await WaitForLightOn(scene);

        await Pair.Server.WaitAssertion(() =>
        {
            var hostileUid = SpawnNear(scene, NanoTrasenMob, 2, 0);
            var hostileCoordinates = scene.EntManager.GetComponent<TransformComponent>(hostileUid).Coordinates;
            var perceptionSystem = scene.EntManager.System<NpcPerceptionSystem>();
            perceptionSystem.SetContact(scene.NpcUid, hostileUid, new NpcContact(NpcContactState.Visible,
                scene.Now, scene.Now, scene.Now, hostileCoordinates, Vector2.Zero, null, Reacted: true));
            Assert.That(perceptionSystem.InCombatContact(scene.NpcUid), "the NPC should be in a fight, or the test proves nothing");

            SpawnNear(scene, TestLamp, 0, 0);
        });

        if (staysOn)
            await AssertStays(scene, () => scene.LightOn, SettleTime(scene.Flashlight) * 2, "in a fight, it should keep its light as it was");
        else
            await RunUntil(scene, () => !scene.LightOn, SettleTime(scene.Flashlight) * 2, "free to switch in a fight, the lamp should switch it off");
    }

    /// <summary>
    ///     A dead cell refuses to light, and the NPC waits its retry time before trying again, so the fail click is not
    ///         heard every check.
    /// </summary>
    [Test]
    public async Task TestDeadCellRetriesAfterWait()
    {
        var scene = await SetUp(lightPrototype: DeadFlashlight);
        var flashlightComponent = scene.Flashlight;

        // The first check comes within one interval of spawning; two leave room for the tick it lands on.
        await RunFor(flashlightComponent.CheckInterval * 2);

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(scene.LightOn, Is.False, "a dead cell should not light");
            Assert.That(flashlightComponent.NextSwitch,
                Is.GreaterThanOrEqualTo(scene.Now + flashlightComponent.FailedRetry - flashlightComponent.CheckInterval * 3),
                "after a refusal it should wait its retry time before trying again");
        });
    }

    /// <summary>
    ///     What the light is for: a still hostile in the dark, past the range anything is seen at unlit, goes unseen
    ///         until the NPC facing it lights up.
    /// </summary>
    [Test]
    public async Task TestLightRevealsHostileInItsCone()
    {
        var scene = await SetUp(equip: false);
        var hostileUid = EntityUid.Invalid;
        var perceptionSystem = scene.EntManager.System<NpcPerceptionSystem>();

        await Pair.Server.WaitAssertion(() =>
        {
            var hostileDistance = (int) MathF.Ceiling(scene.EntManager.GetComponent<NpcPerceptionComponent>(scene.NpcUid).ProximityRange) + 2;
            hostileUid = SpawnNear(scene, NanoTrasenMob, hostileDistance, 0);

            Assert.That(scene.EntManager.System<Content.Shared.Inventory.InventorySystem>()
                .TryEquip(scene.NpcUid, scene.LightUid, PocketSlot, silent: true, force: true));
            FaceLightTowards(scene, new Vector2(1f, 0f));

            perceptionSystem.UpdateNow(scene.NpcUid);
            Assert.That(perceptionSystem.IsVisible(scene.NpcUid, hostileUid), Is.False,
                "with its light off, the still hostile in the dark should go unseen");
        });

        await WaitForLightOn(scene);

        await Pair.Server.WaitAssertion(() =>
        {
            perceptionSystem.UpdateNow(scene.NpcUid);
            Assert.That(perceptionSystem.IsVisible(scene.NpcUid, hostileUid), "with its light on it, the hostile should be seen");
        });
    }

    /// <summary>
    ///     Turns the NPC so its pocketed light's cone points along <paramref name="worldDirection"/>: its blind spot the
    ///         other way.
    /// </summary>
    private void FaceLightTowards(Scene scene, Vector2 worldDirection)
    {
        var transformSystem = scene.EntManager.System<SharedTransformSystem>();
        var pointLightComponent = scene.EntManager.GetComponent<Robust.Server.GameObjects.PointLightComponent>(scene.LightUid);
        var mask = Pair.Server.ResolveDependency<IPrototypeManager>().Index(pointLightComponent.LightMask!.Value);

        Assert.That(KsLightMaskBlindSpot.TryGetDirection(pointLightComponent, mask, transformSystem.GetWorldRotation(scene.LightUid), out var blindSpot));
        var wanted = Angle.FromWorldVec(-worldDirection);
        transformSystem.SetWorldRotation(scene.NpcUid, transformSystem.GetWorldRotation(scene.NpcUid) + (wanted - blindSpot));
    }
}
