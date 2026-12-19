#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Audio.ContinuousSound;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Audio.ContinuousSound;

/// <summary>
///     Continuous sounds driven from YAML alone: on from spawn, while toggled on, while powered.
/// </summary>
[TestFixture]
[TestOf(typeof(KsContinuousSoundTriggerSystem))]
public sealed class KsContinuousSoundTriggerTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly ProtoId<KsContinuousSoundPrototype> _sound = "KsTestContinuousTrigger";
    private readonly EntProtoId _alwaysOn = "KsTestContinuousAlwaysOn";
    private readonly EntProtoId _toggled = "KsTestContinuousToggled";
    private readonly EntProtoId _toggledOnAtSpawn = "KsTestContinuousToggledOnAtSpawn";
    private readonly EntProtoId _powered = "KsTestContinuousPowered";

    [TestPrototypes]
    private const string Prototypes = @"
- type: ksContinuousSound
  id: KsTestContinuousTrigger
  loop:
    path: /Audio/Effects/metal_scrape1.ogg

- type: entity
  id: KsTestContinuousAlwaysOn
  components:
  - type: KsContinuousSound
    activeSince:
      KsTestContinuousTrigger: 0

- type: entity
  id: KsTestContinuousToggled
  components:
  - type: ItemToggle
  - type: KsContinuousSoundOnToggle
    sound: KsTestContinuousTrigger

- type: entity
  parent: KsTestContinuousToggled
  id: KsTestContinuousToggledOnAtSpawn
  components:
  - type: ItemToggle
    activated: true

- type: entity
  id: KsTestContinuousPowered
  components:
  - type: ApcPowerReceiver
    needsPower: false
  - type: KsContinuousSoundOnPowered
    sound: KsTestContinuousTrigger
";

    [Test]
    public async Task TestASoundListedInYamlIsOnFromSpawn()
    {
        var continuousSoundSystem = Server.System<KsSharedContinuousSoundSystem>();
        var testMap = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var uid = Server.EntMan.SpawnEntity(_alwaysOn, testMap.MapCoords);
            Assert.That(continuousSoundSystem.IsActive(uid, _sound));
            Assert.That(Server.EntMan.GetComponent<KsContinuousSoundComponent>(uid).ActiveSince[_sound],
                Is.EqualTo(SGameTiming.CurTime), "on from the moment it spawned, not from the start of the round");
        });
    }

    [Test]
    public async Task TestTheSoundFollowsTheToggle()
    {
        var continuousSoundSystem = Server.System<KsSharedContinuousSoundSystem>();
        var itemToggleSystem = Server.System<ItemToggleSystem>();
        var testMap = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var uid = Server.EntMan.SpawnEntity(_toggled, testMap.MapCoords);
            Assert.That(continuousSoundSystem.IsActive(uid, _sound), Is.False, "off while the item is off");

            Assert.That(itemToggleSystem.TryActivate(uid, predicted: false));
            Assert.That(continuousSoundSystem.IsActive(uid, _sound), "on when it is switched on");

            Assert.That(itemToggleSystem.TryDeactivate(uid, predicted: false));
            Assert.That(continuousSoundSystem.IsActive(uid, _sound), Is.False, "and off again with it");

            var onAtSpawnUid = Server.EntMan.SpawnEntity(_toggledOnAtSpawn, testMap.MapCoords);
            Assert.That(continuousSoundSystem.IsActive(onAtSpawnUid, _sound), "an item that spawns switched on is on from the start");
        });
    }

    [Test]
    public async Task TestTheSoundFollowsPower()
    {
        var continuousSoundSystem = Server.System<KsSharedContinuousSoundSystem>();
        var powerReceiverSystem = Server.System<SharedPowerReceiverSystem>();
        var testMap = await Pair.CreateTestMap();

        var uid = EntityUid.Invalid;
        await Server.WaitPost(() => uid = Server.EntMan.SpawnEntity(_powered, testMap.MapCoords));
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(powerReceiverSystem.IsPowered(uid), "setup: a machine that needs no power is powered");
            Assert.That(continuousSoundSystem.IsActive(uid, _sound), "on while powered");
            powerReceiverSystem.SetPowerDisabled(uid, true);
        });

        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(powerReceiverSystem.IsPowered(uid), Is.False, "setup: switched off");
            Assert.That(continuousSoundSystem.IsActive(uid, _sound), Is.False, "off once the power goes");
        });
    }
}
