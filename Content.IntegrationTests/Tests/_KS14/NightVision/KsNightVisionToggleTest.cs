#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.NightVision;
using Content.Client.Actions;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.NightVision;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Inventory;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.NightVision;

/// <summary>
///     Worn night vision goggles switched by the player, through their client's predicted toggle action, as a player
///         has it. The client's night vision must go straight on and straight off: a state reset puts the server's
///         value back until the server has the toggle too, and if the client worked its night vision out then, or
///         didn't toggle again on the re-predicted ticks, it went off and back on, the put-on animation and sound
///         starting over.
/// </summary>
[TestFixture]
[TestOf(typeof(PhosphorNightVisionSystem))]
[TestOf(typeof(SharedPhosphorNightVisionSystem))]
public sealed class KsNightVisionToggleTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private static readonly EntProtoId GogglesPrototype = "KsTestToggleNightVisionGoggles";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestToggleNightVisionGoggles
  components:
  - type: Clothing
    slots: [eyes]
  - type: Item
  - type: PhosphorNightVision
    relayOverlay: true
    action: ActionTogglePhosphorNightVision
  - type: WearablePhosphorNightVision
  - type: NpcDarkVision
";

    [Test]
    public async Task ToggleActionSwitchesStraightOnAndOff()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid viewerUid = default, gogglesUid = default;

        await Server.WaitPost(() =>
        {
            viewerUid = SEntMan.SpawnAtPosition(HumanPrototype, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, viewerUid);
            gogglesUid = SEntMan.SpawnAtPosition(GogglesPrototype, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(viewerUid, gogglesUid, "eyes", silent: true, force: true), Is.True,
                "precondition: the viewer wears the goggles");
        });
        await Pair.RunTicksSync(10);

        var actionNetEntity = NetEntity.Invalid;
        await Server.WaitAssertion(() =>
        {
            var toggles = SEntMan.System<SharedActionsSystem>().GetActions(viewerUid)
                .Where(action => action.Comp.Container == gogglesUid)
                .ToList();
            Assert.That(toggles, Has.Count.EqualTo(1), "precondition: wearing the goggles gives their toggle action");
            actionNetEntity = SEntMan.GetNetEntity(toggles[0].Owner);
        });

        await Client.WaitAssertion(() =>
            Assert.That(Client.System<PhosphorNightVisionSystem>().Phase, Is.EqualTo(PhosphorNightVisionPhase.Off),
                "precondition: the goggles are off"));

        var switchingOn = await ToggleAndRecordPhases(actionNetEntity);
        Assert.Multiple(() =>
        {
            Assert.That(switchingOn, Does.Not.Contain(PhosphorNightVisionPhase.TakingOff),
                $"switching the goggles on should not take them off on the way: {string.Join(", ", switchingOn)}");
            Assert.That(switchingOn.Last(), Is.EqualTo(PhosphorNightVisionPhase.On), "the goggles should end up on");
        });

        var switchingOff = await ToggleAndRecordPhases(actionNetEntity);
        Assert.Multiple(() =>
        {
            Assert.That(switchingOff, Does.Not.Contain(PhosphorNightVisionPhase.PuttingOn),
                $"switching the goggles off should not put them back on on the way: {string.Join(", ", switchingOff)}");
            Assert.That(switchingOff.Last(), Is.EqualTo(PhosphorNightVisionPhase.Off), "the goggles should end up off");
        });
    }

    /// <summary>
    ///     Goggles taken off by the server, the client not predicting it, switch the client's night vision off.
    /// </summary>
    [Test]
    public async Task TakenOffByTheServerSwitchesOff()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid viewerUid = default, gogglesUid = default;

        await Server.WaitPost(() =>
        {
            viewerUid = SEntMan.SpawnAtPosition(HumanPrototype, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, viewerUid);
            gogglesUid = SEntMan.SpawnAtPosition(GogglesPrototype, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(viewerUid, gogglesUid, "eyes", silent: true, force: true), Is.True,
                "precondition: the viewer wears the goggles");
        });
        await Pair.RunTicksSync(10);

        await Server.WaitPost(() => SEntMan.System<SharedPhosphorNightVisionSystem>().SetEnabled(gogglesUid, true, viewerUid));
        await Pair.RunTicksSync(60);
        await Client.WaitAssertion(() =>
            Assert.That(Client.System<PhosphorNightVisionSystem>().Phase, Is.EqualTo(PhosphorNightVisionPhase.On),
                "precondition: the goggles are on"));

        await Server.WaitPost(() =>
            Assert.That(SEntMan.System<InventorySystem>().TryUnequip(viewerUid, "eyes", silent: true, force: true), Is.True,
                "precondition: the goggles come off"));
        await Pair.RunTicksSync(60);

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<PhosphorNightVisionComponent>(gogglesUid).Enabled, Is.False,
                "goggles taken off should switch off on the server"));
        await Client.WaitAssertion(() =>
        {
            Assert.That(Client.System<PhosphorNightVisionSystem>().Phase, Is.EqualTo(PhosphorNightVisionPhase.Off),
                "goggles taken off should switch the client's night vision off");
            Assert.That(CEntMan.GetComponent<PhosphorNightVisionComponent>(Pair.ToClientUid(gogglesUid)).Enabled, Is.False,
                "the client should hear that the goggles taken off are off");
        });
    }

    /// <summary>
    ///     Presses the toggle action through the client, then records the client's night vision phase each tick for
    ///         long enough for the server to answer, the animation to play and the action to come off cooldown.
    /// </summary>
    private async Task<List<PhosphorNightVisionPhase>> ToggleAndRecordPhases(NetEntity actionNetEntity)
    {
        await Client.WaitPost(() =>
        {
            var actionUid = CEntMan.GetEntity(actionNetEntity);
            CEntMan.System<ActionsSystem>().TriggerAction((actionUid, CEntMan.GetComponent<ActionComponent>(actionUid)));
        });

        // Past the action's two-second use delay too, so that the next press isn't refused.
        var phases = new List<PhosphorNightVisionPhase>();
        for (var tick = 0; tick < 90; tick++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => phases.Add(Client.System<PhosphorNightVisionSystem>().Phase));
        }

        return phases;
    }
}
