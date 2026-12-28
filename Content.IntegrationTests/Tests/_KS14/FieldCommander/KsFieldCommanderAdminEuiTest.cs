#nullable enable
using System.Collections.Generic;
using System.Linq;
using KsFieldCommanderAdminWindow = Content.Client._KS14.FieldCommander.Admin.KsFieldCommanderAdminWindow;
using Content.Client.UserInterface.ControlExtensions;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.FieldCommander;
using Content.Server._KS14.FieldCommander.Admin;
using Content.Server.Administration.Managers;
using Content.Shared._KS14.FieldCommander;
using Content.Shared.GameTicking.Components;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.FieldCommander;

/// <summary>
///     The field commander admin window's server side: only an admin's messages are acted on, each reaches the
///         commander it names, bad input changes nothing, and the state it sends carries what the tabs show.
/// </summary>
[TestFixture]
[TestOf(typeof(KsFieldCommanderAdminEui))]
public sealed class KsFieldCommanderAdminEuiTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId NanotrasenObjective = "KsScenarioObjectiveNanotrasen";

    // Ids that exist only in the test prototypes below.
    private readonly EntProtoId _rule = "KsTestFcAdminEuiRule";
    private readonly EntProtoId _unit = "KsTestFcAdminEuiUnit";
    private readonly EntProtoId _otherUnit = "KsTestFcAdminEuiOtherUnit";
    private readonly EntProtoId _defender = "KsTestFcAdminEuiDefender";
    private readonly EntProtoId _missing = "KsTestFcAdminEuiNoSuchPrototype";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestFcAdminEuiUnit
  components:
  - type: MobState

- type: entity
  id: KsTestFcAdminEuiOtherUnit
  components:
  - type: MobState

- type: entity
  id: KsTestFcAdminEuiDefender
  components:
  - type: MobState
  - type: ScenarioFactionMember
    id: Nanotrasen

- type: entity
  parent: BaseGameRule
  id: KsTestFcAdminEuiRule
  components:
  - type: KsFieldCommanderRule
    minSpawnDistance: 6
    maxSpawnDistance: 14
    minDefenderDistance: 2
    minPodDefenderDistance: 2
    minPodObjectiveDistance: 6
    defenderSightRange: 1
    safeZoneRadius: 1
    uplinkPrototype: null
    briefingAnnouncement: null
    endlessVote: false
    hardMaxAlive: 20
    phases:
    - name: ks-fieldcommander-phase-probing
      start: 1000
      waveInterval: 1000
      budget: 5
    - name: ks-fieldcommander-phase-siege
      start: 2000
      waveInterval: 500
      budget: 9
    assets:
    - entity: KsTestFcAdminEuiUnit
      count: 2
      cost: 3
      weight: 4
      minPhase: 1
      maxAlive: 5
      delivery: Pod
      tags: [ infantry, elite ]
      guaranteedEveryWaves: 3
      guaranteedOnPhaseEnter: true
      standOff: 12
      killPoints: 40
      giveOrders: false
      announcement: ks-fieldcommander-asset-sniper
    - entity: KsTestFcAdminEuiUnit
      disabled: true
    - entity: KsTestFcAdminEuiUnit
";

    private EntityUid _ruleUid;

    private KsFieldCommanderRuleComponent RuleComponent => Server.EntMan.GetComponent<KsFieldCommanderRuleComponent>(_ruleUid);

    private NetEntity RuleNetEntity => Server.EntMan.GetNetEntity(_ruleUid);

    /// <summary>
    ///     Starts the test commander in its first phase, with the test player an admin or not, and playing a defender
    ///         on a floor its units can walk in on, so that a wave can go.
    /// </summary>
    private async Task StartCommander(bool admin, bool defender = false)
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            Server.EntMan.SpawnAtPosition(NanotrasenObjective, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            if (defender)
            {
                KsFieldCommanderTestHelpers.FillFloor(Server, testMap, halfExtent: 20);
                var body = Server.EntMan.SpawnAtPosition(_defender, new EntityCoordinates(testMap.Grid, 2.5f, 0.5f));
                Server.PlayerMan.SetAttachedEntity(Pair.Player!, body);
            }

            _ruleUid = KsFieldCommanderTestHelpers.StartRules(Server, _rule).CommanderUid;
        });

        await Pair.RunTicksSync(3);

        await Server.WaitPost(() =>
        {
            var adminManager = Server.ResolveDependency<IAdminManager>();
            var session = Pair.Player!;
            if (admin)
            {
                adminManager.PromoteHost(session);
                if (!adminManager.IsAdmin(session))
                    adminManager.ReAdmin(session);
            }
            else if (adminManager.IsAdmin(session))
            {
                adminManager.DeAdmin(session);
            }

            Assert.That(adminManager.HasAdminFlag(session, KsFieldCommanderAdminEui.RequiredFlags), Is.EqualTo(admin));

            Server.System<KsFieldCommanderRuleSystem>().SetPhase(
                (_ruleUid, RuleComponent, Server.EntMan.GetComponent<GameRuleComponent>(_ruleUid)), 0);
        });

        await Pair.RunTicksSync(3);
    }

    /// <summary>
    ///     Handles a message as one arriving from the test player's window: opened for them, as the command opens it.
    /// </summary>
    private void Handle(KsFieldCommanderAdminEuiMessage message)
    {
        var eui = Server.System<KsFieldCommanderAdminEuiSystem>().OpenEui(Pair.Player!);
        eui.HandleMessage(message);
    }

    [Test]
    public async Task ANonAdminsMessagesAreIgnored()
    {
        await StartCommander(admin: false);

        await Server.WaitAssertion(() =>
        {
            var component = RuleComponent;
            var nextWave = component.NextWaveTime;
            var cost = component.Assets[0].Cost;
            var budget = component.Phases[0].Budget;
            var assets = component.Assets.Count;

            var messages = new KsFieldCommanderAdminEuiMessage[]
            {
                new KsFieldCommanderAdminSetPausedMessage(RuleNetEntity, true),
                new KsFieldCommanderAdminForceWaveMessage(RuleNetEntity),
                new KsFieldCommanderAdminSetPhaseMessage(RuleNetEntity, 1),
                new KsFieldCommanderAdminEditPhaseMessage(RuleNetEntity, 0, null, null, 99f),
                new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(Cost: 77f)),
                new KsFieldCommanderAdminAddAssetMessage(RuleNetEntity, new KsFieldCommanderAdminAssetValues(Entity: _unit.Id)),
                new KsFieldCommanderAdminSetAssetDisabledMessage(RuleNetEntity, 0, true),
                new KsFieldCommanderAdminQueueWaveMessage(RuleNetEntity, [new KsFieldCommanderAdminPurchase(0, 1)], "ignored", false),
            };

            foreach (var message in messages)
                Handle(message);

            Assert.Multiple(() =>
            {
                Assert.That(Server.System<KsFieldCommanderRuleSystem>().IsPaused(component), Is.False, "a non-admin paused the commander");
                Assert.That(component.NextWaveTime, Is.EqualTo(nextWave), "a non-admin forced a wave");
                Assert.That(component.PhaseIndex, Is.Zero, "a non-admin moved the phase");
                Assert.That(component.Phases[0].Budget, Is.EqualTo(budget), "a non-admin edited a phase");
                Assert.That(component.Assets[0].Cost, Is.EqualTo(cost), "a non-admin edited an asset");
                Assert.That(component.Assets, Has.Count.EqualTo(assets), "a non-admin added an asset");
                Assert.That(component.Assets[0].Disabled, Is.False, "a non-admin disabled an asset");
                Assert.That(component.QueuedWaves, Is.Empty, "a non-admin queued a wave");
            });

            Assert.That(Server.System<KsFieldCommanderAdminEuiSystem>().TryGetEui(Pair.Player!, out _), Is.False,
                "the window stays open for a player who is no admin");
        });
    }

    [Test]
    public async Task EachMessageChangesTheCommander()
    {
        await StartCommander(admin: true);

        await Server.WaitAssertion(() =>
        {
            var system = Server.System<KsFieldCommanderRuleSystem>();
            var component = RuleComponent;

            Handle(new KsFieldCommanderAdminSetPausedMessage(RuleNetEntity, true));
            Assert.That(system.IsPaused(component), Is.True, "pause");
            Handle(new KsFieldCommanderAdminSetPausedMessage(RuleNetEntity, false));
            Assert.That(system.IsPaused(component), Is.False, "unpause");

            var nextWave = component.NextWaveTime;
            Handle(new KsFieldCommanderAdminForceWaveMessage(RuleNetEntity));
            Assert.That(component.NextWaveTime, Is.Not.EqualTo(nextWave), "a forced wave counts the wait for the next from now");

            Handle(new KsFieldCommanderAdminEditPhaseMessage(RuleNetEntity, 1, System.TimeSpan.FromSeconds(1500), System.TimeSpan.FromSeconds(42), 12.5f));
            Assert.That(component.Phases[1].Start, Is.EqualTo(System.TimeSpan.FromSeconds(1500)), "phase start");
            Assert.That(component.Phases[1].WaveInterval, Is.EqualTo(System.TimeSpan.FromSeconds(42)), "wave interval");
            Assert.That(component.Phases[1].Budget, Is.EqualTo(12.5f), "budget");

            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(
                Entity: _otherUnit.Id, Count: 3, Cost: 6f, Weight: 7f, MinPhase: 0, MaxAlive: 8, Delivery: (byte)KsFieldCommanderDelivery.Foot,
                GuaranteedEveryWaves: 4, GuaranteedOnPhaseEnter: false, Tags: [" pod ", "objective"])));
            var asset = component.Assets[0];
            Assert.Multiple(() =>
            {
                Assert.That(asset.Entity, Is.EqualTo(_otherUnit), "prototype");
                Assert.That(asset.Count, Is.EqualTo(3), "count");
                Assert.That(asset.Cost, Is.EqualTo(6f), "cost");
                Assert.That(asset.Weight, Is.EqualTo(7f), "weight");
                Assert.That(asset.MinPhase, Is.Zero, "min phase");
                Assert.That(asset.MaxAlive, Is.EqualTo(8), "max alive");
                Assert.That(asset.Delivery, Is.EqualTo(KsFieldCommanderDelivery.Foot), "delivery");
                Assert.That(asset.GuaranteedEveryWaves, Is.EqualTo(4), "guaranteed every");
                Assert.That(asset.GuaranteedOnPhaseEnter, Is.False, "guaranteed on phase start");
                Assert.That(asset.Tags, Is.EquivalentTo(new[] { "pod", "objective" }), "tags, trimmed, in place of the old ones");
            });

            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(
                StandOff: 30f, KillPoints: 25, GiveOrders: true, HumanoidName: "ks-fieldcommander-unit-name",
                Announcement: "", Intel: " ks-fieldcommander-intel-sniper ")));
            Assert.Multiple(() =>
            {
                Assert.That(asset.StandOff, Is.EqualTo(30f), "stand-off");
                Assert.That(asset.KillPoints, Is.EqualTo(25), "kill points");
                Assert.That(asset.GiveOrders, Is.True, "orders");
                Assert.That(asset.HumanoidName, Is.EqualTo(new Robust.Shared.Localization.LocId("ks-fieldcommander-unit-name")), "humanoid name");
                Assert.That(asset.Announcement, Is.Null, "a blank announcement clears it");
                Assert.That(asset.Intel, Is.EqualTo(new Robust.Shared.Localization.LocId("ks-fieldcommander-intel-sniper")), "intel, trimmed");
            });

            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(KillPoints: -1)));
            Assert.That(asset.KillPoints, Is.Null, "negative kill points go back to the cost's share");

            // Fields left out stay as they are.
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(GuaranteedOnPhaseEnter: true)));
            Assert.That(asset.StandOff, Is.EqualTo(30f), "a stand-off left out is kept");
            Assert.That(asset.GuaranteedOnPhaseEnter, Is.True);
            Assert.That(asset.Tags, Has.Count.EqualTo(2), "tags left out are kept");
            Assert.That(asset.GuaranteedEveryWaves, Is.EqualTo(4));

            var count = component.Assets.Count;
            Handle(new KsFieldCommanderAdminAddAssetMessage(RuleNetEntity, new KsFieldCommanderAdminAssetValues(Entity: _otherUnit.Id, GuaranteedEveryWaves: 2, Tags: ["elite"])));
            Assert.That(component.Assets, Has.Count.EqualTo(count + 1), "add");
            Assert.That(component.Assets[count].Entity, Is.EqualTo(_otherUnit));
            Assert.That(component.Assets[count].GuaranteedEveryWaves, Is.EqualTo(2), "an added asset's schedule");
            Assert.That(component.Assets[count].Tags, Is.EquivalentTo(new[] { "elite" }));

            Handle(new KsFieldCommanderAdminSetAssetDisabledMessage(RuleNetEntity, 1, false));
            Assert.That(component.Assets[1].Disabled, Is.False, "enable");
            Handle(new KsFieldCommanderAdminSetAssetDisabledMessage(RuleNetEntity, 0, true));
            Assert.That(component.Assets[0].Disabled, Is.True, "disable");
            Assert.That(component.Assets, Has.Count.EqualTo(count + 1), "disabling removes nothing");

            Handle(new KsFieldCommanderAdminQueueWaveMessage(RuleNetEntity,
                [new KsFieldCommanderAdminPurchase(1, 2), new KsFieldCommanderAdminPurchase(count, 1)], "  Here they come.  ", false));
            Assert.That(component.QueuedWaves, Has.Count.EqualTo(1), "queue");
            Assert.That(component.QueuedWaves[0].Announcement, Is.EqualTo("Here they come."));
            Assert.That(component.QueuedWaves[0].Purchases.Select(purchase => (purchase.Asset, purchase.Count)),
                Is.EqualTo(new[] { (1, 2), (count, 1) }));

            // No defenders here, so the wave cannot go and waits at the front, ahead of the one queued before.
            // A new interval, so that the forced wave's next one lands somewhere else than the last forced one's.
            Handle(new KsFieldCommanderAdminEditPhaseMessage(RuleNetEntity, 0, null, System.TimeSpan.FromSeconds(77), null));
            nextWave = component.NextWaveTime;
            Handle(new KsFieldCommanderAdminQueueWaveMessage(RuleNetEntity, [new KsFieldCommanderAdminPurchase(1, 1)], "Now.", true));
            Assert.That(component.QueuedWaves, Has.Count.EqualTo(2), "send now");
            Assert.That(component.QueuedWaves[0].Announcement, Is.EqualTo("Now."), "a wave sent now goes ahead of the queue");
            Assert.That(component.NextWaveTime, Is.Not.EqualTo(nextWave), "a wave sent now is forced");

            Handle(new KsFieldCommanderAdminRemoveQueuedWaveMessage(RuleNetEntity, component.QueuedWaves[0].Id));
            Assert.That(component.QueuedWaves.Select(wave => wave.Announcement), Is.EqualTo(new[] { "Here they come." }),
                "remove a queued wave");

            Handle(new KsFieldCommanderAdminSetPhaseMessage(RuleNetEntity, 1));
            Assert.That(component.PhaseIndex, Is.EqualTo(1), "set phase");
        });
    }

    [Test]
    public async Task BadInputIsRefused()
    {
        await StartCommander(admin: true);

        await Server.WaitAssertion(() =>
        {
            var component = RuleComponent;
            var asset = component.Assets[0];
            var (entity, cost, weight) = (asset.Entity, asset.Cost, asset.Weight);
            var tags = asset.Tags.ToList();
            var (standOff, announcement) = (asset.StandOff, asset.Announcement);
            var phase = component.Phases[0];
            var (start, interval, budget) = (phase.Start, phase.WaveInterval, phase.Budget);
            var assets = component.Assets.Count;

            // Unknown prototypes.
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(Entity: _missing.Id)));
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(Humanoid: _missing.Id)));
            Handle(new KsFieldCommanderAdminAddAssetMessage(RuleNetEntity, new KsFieldCommanderAdminAssetValues(Entity: _missing.Id)));
            Handle(new KsFieldCommanderAdminAddAssetMessage(RuleNetEntity, new KsFieldCommanderAdminAssetValues(Cost: 1f)));

            // Non-finite and out-of-range numbers.
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(Cost: float.NaN)));
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(Weight: float.PositiveInfinity)));
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(Delivery: 200)));
            Handle(new KsFieldCommanderAdminEditPhaseMessage(RuleNetEntity, 0, null, null, float.NegativeInfinity));
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(Cost: 9f, StandOff: float.NaN)));

            // Locale ids with no string, each refusing the whole edit.
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(Cost: 9f, Announcement: "ks-test-no-such-string")));
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(Cost: 9f, Intel: "ks-test-no-such-string")));
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(Cost: 9f, HumanoidName: "ks-test-no-such-string")));
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(Cost: 9f, HumanoidName: " ")));

            // Bad tags, each refusing the whole edit, the cost with them.
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(Cost: 9f, Tags: ["ok", " "])));
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(Cost: 9f, Tags: ["a,b"])));
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(Cost: 9f,
                Tags: [new string('x', KsFieldCommanderRuleSystem.MaxEditedTagLength + 1)])));
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(Cost: 9f,
                Tags: Enumerable.Range(0, KsFieldCommanderRuleSystem.MaxEditedTags + 1).Select(i => $"t{i}").ToList())));
            Handle(new KsFieldCommanderAdminAddAssetMessage(RuleNetEntity, new KsFieldCommanderAdminAssetValues(Entity: _unit.Id, Tags: [""])));
            Handle(new KsFieldCommanderAdminEditPhaseMessage(RuleNetEntity, 0, component.Phases[1].Start + System.TimeSpan.FromSeconds(1), null, null));

            // Bad indices.
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 99, new KsFieldCommanderAdminAssetValues(Cost: 1f)));
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, -1, new KsFieldCommanderAdminAssetValues(Cost: 1f)));
            Handle(new KsFieldCommanderAdminSetAssetDisabledMessage(RuleNetEntity, 99, true));
            Handle(new KsFieldCommanderAdminEditPhaseMessage(RuleNetEntity, 99, null, null, 1f));
            Handle(new KsFieldCommanderAdminSetPhaseMessage(RuleNetEntity, 99));
            Handle(new KsFieldCommanderAdminQueueWaveMessage(RuleNetEntity, [new KsFieldCommanderAdminPurchase(99, 1)], null, false));
            Handle(new KsFieldCommanderAdminQueueWaveMessage(RuleNetEntity, [new KsFieldCommanderAdminPurchase(1, 1)], null, false)); // disabled
            Handle(new KsFieldCommanderAdminQueueWaveMessage(RuleNetEntity, [], null, false));
            Handle(new KsFieldCommanderAdminQueueWaveMessage(RuleNetEntity, null!, null, false));

            // A message naming something that is not a running commander is not applied to the one that is.
            var notARule = Server.EntMan.GetNetEntity(Server.EntMan.SpawnEntity(null, MapCoordinates.Nullspace));
            Handle(new KsFieldCommanderAdminEditAssetMessage(notARule, 0, new KsFieldCommanderAdminAssetValues(Cost: 9f)));
            Handle(new KsFieldCommanderAdminSetPausedMessage(notARule, true));
            Handle(new KsFieldCommanderAdminEditPhaseMessage(NetEntity.Invalid, 0, null, null, 3f));

            Assert.Multiple(() =>
            {
                Assert.That(asset.Entity, Is.EqualTo(entity), "an unknown prototype was taken");
                Assert.That(asset.Cost, Is.EqualTo(cost), "a bad cost was taken");
                Assert.That(asset.Weight, Is.EqualTo(weight), "a bad weight was taken");
                Assert.That(asset.StandOff, Is.EqualTo(standOff), "a bad stand-off was taken");
                Assert.That(asset.Announcement, Is.EqualTo(announcement), "an unknown locale id was taken");
                Assert.That(asset.Tags, Is.EquivalentTo(tags), "bad tags were taken");
                Assert.That(asset.Delivery, Is.EqualTo(KsFieldCommanderDelivery.Pod), "an undefined delivery was taken");
                Assert.That(phase.Start, Is.EqualTo(start), "a start out of order was taken");
                Assert.That(phase.WaveInterval, Is.EqualTo(interval));
                Assert.That(phase.Budget, Is.EqualTo(budget), "a bad budget was taken");
                Assert.That(component.Assets, Has.Count.EqualTo(assets), "a bad asset was added");
                Assert.That(component.Assets.Any(a => a.Disabled && a != component.Assets[1]), Is.False, "a bad index disabled something");
                Assert.That(component.PhaseIndex, Is.Zero, "a bad phase index moved the phase");
                Assert.That(component.QueuedWaves, Is.Empty, "a bad wave was queued");
                Assert.That(Server.System<KsFieldCommanderRuleSystem>().IsPaused(component), Is.False, "a stale commander was paused");
            });

            // Huge numbers are kept to the server's limits.
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(Count: int.MaxValue, Cost: 1e30f, MaxAlive: -4)));
            Assert.That(asset.Count, Is.EqualTo(KsFieldCommanderRuleSystem.MaxEditedCount));
            Assert.That(asset.Cost, Is.EqualTo(KsFieldCommanderRuleSystem.MaxEditedCost));
            Assert.That(asset.MaxAlive, Is.Zero);
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(GuaranteedEveryWaves: int.MaxValue)));
            Assert.That(asset.GuaranteedEveryWaves, Is.EqualTo(KsFieldCommanderRuleSystem.MaxEditedGuaranteedEveryWaves));
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(GuaranteedEveryWaves: -5)));
            Assert.That(asset.GuaranteedEveryWaves, Is.Zero);
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(StandOff: 1e30f, KillPoints: int.MaxValue)));
            Assert.That(asset.StandOff, Is.EqualTo(KsFieldCommanderRuleSystem.MaxEditedStandOff));
            Assert.That(asset.KillPoints, Is.EqualTo(KsFieldCommanderRuleSystem.MaxEditedKillPoints));
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, 0, new KsFieldCommanderAdminAssetValues(StandOff: -3f)));
            Assert.That(asset.StandOff, Is.Zero);
            Handle(new KsFieldCommanderAdminEditPhaseMessage(RuleNetEntity, 1, null, System.TimeSpan.MaxValue, 1e30f));
            Assert.That(component.Phases[1].WaveInterval, Is.EqualTo(KsFieldCommanderRuleSystem.MaxEditedTime));
            Assert.That(component.Phases[1].Budget, Is.EqualTo(KsFieldCommanderRuleSystem.MaxEditedBudget));
        });
    }

    /// <summary>
    ///     A status that changes nothing in the queue leaves its rows alone: replacing them each second takes away a press
    ///         on a remove button that has yet to be let go of. One that changes it shows the change.
    /// </summary>
    [Test]
    public async Task TheQueuesButtonsOutliveAStatusThatLeavesTheQueueAsItWas()
    {
        await StartCommander(admin: true, defender: true);
        await Server.WaitPost(() =>
        {
            for (var i = 0; i < 2; i++)
                Assert.That(Server.System<KsFieldCommanderRuleSystem>().TryQueueWave((_ruleUid, RuleComponent), new List<(int, int)> { (0, 1) }, null), Is.True);

            Server.ResolveDependency<IConsoleHost>().ExecuteCommand(Pair.Player!, "ks_fcadmin");
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var window = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<KsFieldCommanderAdminWindow>().Single();
            var state = window.State!;

            // A queue row is what it is and its button; the custom wave tab's rows have buttons of the same name.
            Button[] RemoveButtons() => window.GetControlOfType<Button>(fullTreeSearch: true)
                .Where(button => button.Text == Robust.Shared.Localization.Loc.GetString("ks-fieldcommander-admin-queue-remove") && button.Parent!.ChildCount == 2)
                .ToArray();

            var buttons = RemoveButtons();
            Assert.That(buttons, Has.Length.EqualTo(2), "precondition: a button for each wave queued");

            window.UpdateStatus(state.Rule, state.Status);
            Assert.That(RemoveButtons(), Is.EqualTo(buttons), "the same queue again must keep the same buttons");

            state.Status.QueuedWaves.RemoveAt(0);
            window.UpdateStatus(state.Rule, state.Status);
            Assert.That(RemoveButtons(), Has.Length.EqualTo(1), "a wave gone from the queue goes from the window");
            window.Close();
        });
    }

    [Test]
    public async Task TheStateCarriesWhatTheTabsShow()
    {
        await StartCommander(admin: true, defender: true);

        await Server.WaitPost(() =>
        {
            var component = RuleComponent;
            Assert.That(Server.System<KsFieldCommanderRuleSystem>().TryQueueWave((_ruleUid, component),
                new List<(int, int)> { (0, 2) }, "Queued."), Is.True);

            // Opened as an admin opens it.
            Server.ResolveDependency<IConsoleHost>().ExecuteCommand(Pair.Player!, "ks_fcadmin");
        });

        await Pair.RunTicksSync(10);

        KsFieldCommanderAdminEuiState? state = null;
        await Client.WaitAssertion(() =>
        {
            var window = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children
                .OfType<KsFieldCommanderAdminWindow>()
                .SingleOrDefault();
            Assert.That(window, Is.Not.Null, "ks_fcadmin opened no window on the client");
            state = window!.State;
            Assert.That(state, Is.Not.Null, "the window got no state");
        });

        await Server.WaitAssertion(() =>
        {
            var component = RuleComponent;
            Assert.That(state!.Rule, Is.EqualTo(RuleNetEntity));

            Assert.That(state.Status.PhaseIndex, Is.Zero);
            Assert.That(state.Status.PhaseName, Is.EqualTo(component.Phases[0].Name));
            Assert.That(state.Status.Paused, Is.False);
            Assert.That(state.Status.NextWaveIn, Is.Not.Null);
            Assert.That(state.Status.QueuedWaves, Has.Count.EqualTo(1), "the queue");
            Assert.That(state.Status.QueuedWaves[0].Announcement, Is.EqualTo("Queued."));
            Assert.That(state.Status.QueuedWaves[0].Purchases, Is.EqualTo(new[] { new KsFieldCommanderAdminPurchase(0, 2) }));

            Assert.That(state.Phases, Has.Count.EqualTo(component.Phases.Count));
            for (var i = 0; i < component.Phases.Count; i++)
            {
                Assert.That(state.Phases[i].Name, Is.EqualTo(component.Phases[i].Name));
                Assert.That(state.Phases[i].Start, Is.EqualTo(component.Phases[i].Start));
                Assert.That(state.Phases[i].WaveInterval, Is.EqualTo(component.Phases[i].WaveInterval));
                Assert.That(state.Phases[i].Budget, Is.EqualTo(component.Phases[i].Budget));
            }

            Assert.That(state.Assets, Has.Count.EqualTo(component.Assets.Count));
            for (var i = 0; i < component.Assets.Count; i++)
            {
                var asset = component.Assets[i];
                var data = state.Assets[i];
                Assert.Multiple(() =>
                {
                    Assert.That(data.Entity, Is.EqualTo(asset.Entity?.Id));
                    Assert.That(data.Humanoid, Is.EqualTo(asset.Humanoid?.Id));
                    Assert.That(data.Count, Is.EqualTo(asset.Count));
                    Assert.That(data.Cost, Is.EqualTo(asset.Cost));
                    Assert.That(data.Weight, Is.EqualTo(asset.Weight));
                    Assert.That(data.MinPhase, Is.EqualTo(asset.MinPhase));
                    Assert.That(data.MaxAlive, Is.EqualTo(asset.MaxAlive));
                    Assert.That(state.DeliveryNames[data.Delivery], Is.EqualTo(asset.Delivery.ToString()));
                    Assert.That(data.Tags, Is.EquivalentTo(asset.Tags));
                    Assert.That(data.GuaranteedEveryWaves, Is.EqualTo(asset.GuaranteedEveryWaves));
                    Assert.That(data.GuaranteedOnPhaseEnter, Is.EqualTo(asset.GuaranteedOnPhaseEnter));
                    Assert.That(data.Disabled, Is.EqualTo(asset.Disabled));
                    Assert.That(data.StandOff, Is.EqualTo(asset.StandOff));
                    Assert.That(data.KillPoints, Is.EqualTo(asset.KillPoints));
                    Assert.That(data.GiveOrders, Is.EqualTo(asset.GiveOrders));
                    Assert.That(data.HumanoidName, Is.EqualTo(asset.HumanoidName.Id));
                    Assert.That(data.Announcement, Is.EqualTo(asset.Announcement?.Id));
                    Assert.That(data.Intel, Is.EqualTo(asset.Intel?.Id));
                    Assert.That(data.Living, Is.Zero);
                });
            }

            // So the test checks something other than defaults.
            Assert.That(state.Assets[0].Tags, Is.Not.Empty);
            Assert.That(state.Assets[0].GuaranteedOnPhaseEnter, Is.True);
            Assert.That(state.Assets[1].Disabled, Is.True);
            Assert.That(state.Assets[0].StandOff, Is.Not.Zero);
            Assert.That(state.Assets[0].KillPoints, Is.Not.Null);
            Assert.That(state.Assets[0].GiveOrders, Is.False);
            Assert.That(state.Assets[0].Announcement, Is.Not.Null);
            Assert.That(state.MaxCost, Is.EqualTo(KsFieldCommanderRuleSystem.MaxEditedCost));
        });

        // An asset edited through the window, then sent through it: the wave brings the edited prototype, and the
        //     unit it sends is counted against its asset.
        const int footAsset = 2;
        await Server.WaitPost(() =>
        {
            Handle(new KsFieldCommanderAdminEditAssetMessage(RuleNetEntity, footAsset, new KsFieldCommanderAdminAssetValues(Entity: _otherUnit.Id)));
            Handle(new KsFieldCommanderAdminQueueWaveMessage(RuleNetEntity, [new KsFieldCommanderAdminPurchase(footAsset, 1)], "Now.", true));
        });

        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() =>
        {
            var units = new List<EntityUid>();
            var unitQuery = Server.EntMan.AllEntityQueryEnumerator<KsFieldCommanderUnitComponent>();
            while (unitQuery.MoveNext(out var unitUid, out var unitComponent))
            {
                if (unitComponent.RuleUid == _ruleUid && unitComponent.AssetIndex == footAsset)
                    units.Add(unitUid);
            }

            Assert.That(units, Has.Count.EqualTo(1), "the wave sent now brought no unit of the asset");
            Assert.That(Server.EntMan.GetComponent<MetaDataComponent>(units[0]).EntityPrototype?.ID, Is.EqualTo(_otherUnit.Id),
                "the wave did not bring the prototype the asset was edited to");
            Assert.That(RuleComponent.QueuedWaves.Select(wave => wave.Announcement), Is.EqualTo(new[] { "Queued." }),
                "the wave sent now went, and the one queued before still waits");
        });

        await Client.WaitAssertion(() =>
        {
            var window = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children
                .OfType<KsFieldCommanderAdminWindow>()
                .Single();
            Assert.That(window.State!.Assets[footAsset].Living, Is.EqualTo(1), "a living unit is not counted");
            Assert.That(window.State.Assets[footAsset].Entity, Is.EqualTo(_otherUnit.Id));
            window.Close();
        });
    }
}
