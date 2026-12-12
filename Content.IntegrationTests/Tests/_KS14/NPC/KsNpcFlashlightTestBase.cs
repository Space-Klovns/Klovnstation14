#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.NPC.Lights;
using Content.Server._KS14.NPC.Perception;
using Content.Shared._KS14.CCVar;
using Content.Shared.Inventory;
using Content.Shared.Light.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     The scene the flashlight tests share: an NPC with a light in its pocket on a dark grid (the test map's ambient
///         light is black), and the prototypes for it. Every wait is read off the spawned NPC's component.
/// </summary>
public abstract class KsNpcFlashlightTestBase : GameTest
{
    // Light levels need a server light tree, which the server only builds if told to at startup.
    public override PoolSettings PoolSettings => new() { ServerLightTree = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: BaseItem
  id: KsFlashlightTestFlashlight
  components:
  - type: HandheldLight
  - type: PointLight
    enabled: false
    radius: 6
    energy: 3
    lightMask: ConeSingle
    autoRot: true
  - type: Battery
    maxCharge: 100
    startingCharge: 100

- type: entity
  parent: KsFlashlightTestFlashlight
  id: KsFlashlightTestDeadFlashlight
  components:
  - type: Battery
    maxCharge: 100
    startingCharge: 0

- type: entity
  id: KsFlashlightTestLamp
  components:
  - type: PointLight
    radius: 4
    energy: 5 # bright enough that the NPC beside it is fully lit, not merely above the threshold

- type: entity
  parent: KsSquadTestMobLoner
  id: KsFlashlightTestNpc
  components:
  - type: Inventory
    templateId: human
  - type: ContainerContainer
  - type: KsNpcFlashlight
    idleOff: false
    combatRule: Free

- type: entity
  parent: KsFlashlightTestNpc
  id: KsFlashlightTestNpcIdleOff
  components:
  - type: KsNpcFlashlight
    idleOff: true
    combatRule: Free

- type: entity
  parent: KsFlashlightTestNpc
  id: KsFlashlightTestNpcKeep
  components:
  - type: KsNpcFlashlight
    idleOff: false
    combatRule: Keep

- type: entity
  parent: ClothingEyesBase
  id: KsFlashlightTestGoggles
  components:
  - type: NpcDarkVision
";

    protected const string TestNpc = "KsFlashlightTestNpc";
    protected const string IdleOffNpc = "KsFlashlightTestNpcIdleOff";
    protected const string KeepNpc = "KsFlashlightTestNpcKeep";
    protected const string TestFlashlight = "KsFlashlightTestFlashlight";
    protected const string DeadFlashlight = "KsFlashlightTestDeadFlashlight";
    protected const string TestLamp = "KsFlashlightTestLamp";
    protected const string TestGoggles = "KsFlashlightTestGoggles";
    protected const string PocketSlot = "pocket1";

    protected static readonly Vector2i GridMin = new(-8, -4);
    protected static readonly Vector2i GridMax = new(8, 4);

    /// <summary>
    ///     The NPC on the dark grid, at tile (0, 0), awake only in the sense that its flashlight system runs: its HTN is
    ///         off and its perception looks round only when told to.
    /// </summary>
    protected sealed record Scene(IEntityManager EntManager, IGameTiming Timing, EntityUid GridUid, EntityUid NpcUid, EntityUid LightUid)
    {
        public KsNpcFlashlightComponent Flashlight => EntManager.GetComponent<KsNpcFlashlightComponent>(NpcUid);

        public bool LightOn => EntManager.GetComponent<HandheldLightComponent>(LightUid).Activated;

        /// <summary>The light level below which the NPC wants its light on: its perception's, as the component leaves it unset.</summary>
        public float OnBelowLevel => Flashlight.OnBelowLevel ?? EntManager.GetComponent<NpcPerceptionComponent>(NpcUid).DarkAimLightLevel;

        public TimeSpan Now => Timing.CurTime;
    }

    /// <summary>
    ///     Spawns the scene with light detection on; the light goes in the NPC's pocket after it spawns, unless
    ///         <paramref name="equip"/> is false.
    /// </summary>
    protected async Task<Scene> SetUp(string npcPrototype = TestNpc, string lightPrototype = TestFlashlight, bool equip = true)
    {
        await OverrideCVar(Side.Server, KsCCVars.NpcLightDetection, true);

        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        Scene scene = default!;

        await server.WaitPost(() =>
        {
            var gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, GridMin, GridMax).Owner;
            var npcUid = SpawnAt(entManager, npcPrototype, gridUid, 0, 0);
            var lightUid = entManager.SpawnEntity(lightPrototype, entManager.GetComponent<TransformComponent>(npcUid).Coordinates);

            if (equip)
                Assert.That(entManager.System<InventorySystem>().TryEquip(npcUid, lightUid, PocketSlot, silent: true, force: true));

            entManager.System<NpcPerceptionSystem>().HoldUpdates(npcUid);
            scene = new Scene(entManager, server.ResolveDependency<IGameTiming>(), gridUid, npcUid, lightUid);
        });

        await server.WaitRunTicks(1);
        return scene;
    }

    /// <summary>
    ///     Runs the server for at least <paramref name="time"/>.
    /// </summary>
    protected async Task RunFor(TimeSpan time)
    {
        var tickPeriod = Pair.Server.ResolveDependency<IGameTiming>().TickPeriod;
        await Pair.Server.WaitRunTicks((int) Math.Ceiling(time / tickPeriod) + 1);
    }

    /// <summary>
    ///     Runs the server a check at a time until <paramref name="condition"/> holds, failing with
    ///         <paramref name="message"/> if it still doesn't after <paramref name="cap"/>.
    /// </summary>
    protected async Task RunUntil(Scene scene, Func<bool> condition, TimeSpan cap, string message, Action? eachCheck = null)
    {
        var interval = scene.Flashlight.CheckInterval;
        for (var waited = TimeSpan.Zero; waited <= cap; waited += interval)
        {
            var done = false;
            await Pair.Server.WaitPost(() =>
            {
                eachCheck?.Invoke();
                done = condition();
            });

            if (done)
                return;

            await RunFor(interval);
        }

        Assert.Fail(message);
    }

    /// <summary>
    ///     Runs the server for <paramref name="time"/>, failing with <paramref name="message"/> if
    ///         <paramref name="condition"/> stops holding at any check along the way.
    /// </summary>
    protected async Task AssertStays(Scene scene, Func<bool> condition, TimeSpan time, string message)
    {
        var interval = scene.Flashlight.CheckInterval;
        for (var waited = TimeSpan.Zero; waited <= time; waited += interval)
        {
            await Pair.Server.WaitAssertion(() => Assert.That(condition(), message));
            await RunFor(interval);
        }
    }

    protected async Task Equip(Scene scene, EntityUid itemUid, string slot)
    {
        await Pair.Server.WaitPost(() =>
            Assert.That(scene.EntManager.System<InventorySystem>().TryEquip(scene.NpcUid, itemUid, slot, silent: true, force: true)));
    }

    /// <summary>
    ///     Long enough for the NPC to have looked at least once after any switch it made: its longest hold, then two
    ///         checks.
    /// </summary>
    protected static TimeSpan SettleTime(KsNpcFlashlightComponent flashlightComponent)
    {
        var hold = flashlightComponent.MinOnTime > flashlightComponent.MinOffTime
            ? flashlightComponent.MinOnTime
            : flashlightComponent.MinOffTime;

        return hold + flashlightComponent.CheckInterval * 2;
    }

    /// <summary>
    ///     Waits for the NPC to light up in the dark, as every test starting with its light on needs.
    /// </summary>
    protected async Task WaitForLightOn(Scene scene)
    {
        await RunUntil(scene, () => scene.LightOn, SettleTime(scene.Flashlight) * 2, "the NPC should switch its light on in the dark");
    }

    protected EntityUid SpawnNear(Scene scene, string prototype, int x, int y)
    {
        return SpawnAt(scene.EntManager, prototype, scene.GridUid, x, y);
    }
}
