#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Response;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.NPC.Components;
using Content.Server._KS14.NPC.Home;
using Content.Server._KS14.NPC.Systems;
using Content.Server._KS14.Power;
using Content.Shared._KS14.Power;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Maps;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Records the response's contract events on the server.
/// </summary>
public sealed partial class KsRaidResponseProbeSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;

    public readonly List<KsRaidResponseTriggeredEvent> Triggered = new();
    public readonly List<KsRaidResponseInsertedEvent> Inserted = new();

    public void Clear()
    {
        Triggered.Clear();
        Inserted.Clear();
    }

    [SubscribeLocalEvent]
    private void OnTriggered(ref KsRaidResponseTriggeredEvent args)
    {
        if (_netManager.IsServer)
            Triggered.Add(args);
    }

    [SubscribeLocalEvent]
    private void OnInserted(ref KsRaidResponseInsertedEvent args)
    {
        if (_netManager.IsServer)
            Inserted.Add(args);
    }
}

/// <summary>
///     The raid's response force (mechanism tests, on <see cref="KsRaidTestPrototypes"/>' response rules over the
///         powered, cored test dungeon): each kind of trigger sets it off, once a raid; it cuts the power only if the
///         power is up; a squad of the rule's size comes in at each of the sites, which keep the placement rules; the
///         squads are told the centre until they reach it, then hold it; and with no trigger it never comes.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidResponseSystem))]
public sealed class KsRaidResponseTest : GameTest
{
    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.ResponseRuleId;
    private readonly EntProtoId _quietRule = KsRaidTestPrototypes.Ids.QuietResponseRuleId;
    private readonly EntProtoId _responder = KsRaidTestPrototypes.Ids.ResponderId;
    private readonly EntProtoId _garrison = KsRaidTestPrototypes.Ids.ResponseGarrisonId;
    private readonly EntProtoId _bystander = KsRaidTestPrototypes.Ids.ResponseBystanderId;
    private readonly EntProtoId _loot = KsRaidTestPrototypes.Ids.ResponseLootId;
    private readonly EntProtoId _mob = KsRaidTestPrototypes.Ids.MobId;
    private static readonly EntProtoId HumanPrototype = "MobHuman";

    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    private const float GenerationCapSeconds = 120f;
    private const int SettleTicks = 10;

    /// <summary>
    ///     Slack, in seconds, on top of a wait the response's own data sets.
    /// </summary>
    private const float SlackSeconds = 2f;

    // Any seeds will do; fixed, so a failure is the same failure every run.
    private static readonly int[] Seeds = [101, 202, 303];

    private KsRaidResponseProbeSystem Probe => Server.System<KsRaidResponseProbeSystem>();

    private async Task<(EntityUid RuleUid, EntityUid MapUid)> StartRaid(EntProtoId ruleId)
    {
        await Server.WaitPost(() => Probe.Clear());
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, ruleId);
        var mapUid = await WaitForRaid(ruleUid);
        return (ruleUid, mapUid);
    }

    private async Task<EntityUid> WaitForRaid(EntityUid ruleUid)
    {
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var mapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        await Server.WaitPost(() => KsRaidTestHelpers.SleepNpcs(Pair, mapUid));
        await Pair.RunTicksSync(SettleTicks);
        return mapUid;
    }

    /// <summary>
    ///     A mob made on a map of the test's own and sent into the raid by the deploy pad's own path, so the raid knows
    ///         it as a contractor. The test's one player takes it over, as a contractor needs one.
    /// </summary>
    private async Task<EntityUid> DeployContractor(EntProtoId prototype)
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid mobUid = default;
        await Server.WaitPost(() =>
        {
            mobUid = SEntMan.SpawnEntity(prototype, testMap.GridCoords);
            Assert.That(Server.System<KsRaidDeployPadSystem>().TryDeploy(mobUid), Is.True, "the contractor should deploy");
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, mobUid);
        });

        await Pair.RunTicksSync(1);
        return mobUid;
    }

    private async Task WaitFor(Func<bool> condition, float capSeconds, string message)
    {
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, capSeconds);
        for (var tick = 0; tick < capTicks; tick++)
        {
            if (condition())
                return;

            await Pair.RunTicksSync(1);
        }

        Assert.That(condition(), Is.True, message);
    }

    private EntityCoordinates TileCoordinates(EntityUid mapUid, Vector2i tile)
    {
        var raidMap = SComp<KsRaidMapComponent>(mapUid);
        return SEntMan.System<SharedMapSystem>().GridTileToLocal(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid), tile);
    }

    private Vector2i TileOf(EntityUid mapUid, EntityUid uid)
    {
        var raidMap = SComp<KsRaidMapComponent>(mapUid);
        var transformSystem = SEntMan.System<SharedTransformSystem>();
        return SEntMan.System<SharedMapSystem>().WorldToTile(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid), transformSystem.GetWorldPosition(uid));
    }

    private void Teleport(EntityUid uid, EntityCoordinates coordinates)
    {
        SEntMan.System<SharedTransformSystem>().SetCoordinates(uid, coordinates);
    }

    /// <summary>
    ///     A room tile of the core, the deepest zone.
    /// </summary>
    private Vector2i CoreTile(EntityUid mapUid)
    {
        var raidMap = SComp<KsRaidMapComponent>(mapUid);
        return raidMap.Rooms.First(room => room.Role == KsRaidRoomRole.Core).Tiles[0];
    }

    private List<EntityUid> OnMap(EntityUid mapUid, EntProtoId prototype)
    {
        var found = new List<EntityUid>();
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var metaDataComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == mapUid && metaDataComponent.EntityPrototype?.ID == prototype.Id && !SEntMan.IsQueuedForDeletion(uid))
                found.Add(uid);
        }

        return found;
    }

    private static int IndexOf<T>(KsRaidResponseComponent response) where T : KsRaidResponseTrigger
    {
        var triggers = response.Triggers;
        for (var index = 0; index < triggers.Count; index++)
        {
            if (triggers[index] is T)
                return index;
        }

        Assert.Fail($"precondition: the test rule has a {typeof(T).Name} trigger");
        return -1;
    }

    private float TotalWait(KsRaidResponseComponent response)
    {
        return (float) (response.Delay + response.TelegraphTime).TotalSeconds + SlackSeconds;
    }

    [Test]
    public async Task TheTimeTriggerSendsTwoSquadsOnceAndCutsThePower()
    {
        var (ruleUid, mapUid) = await StartRaid(_rule);
        var response = SComp<KsRaidResponseComponent>(ruleUid);
        var state = SComp<KsRaidResponseStateComponent>(mapUid);
        var powerSystem = Server.System<KsRaidPowerSystem>();
        var ruleSystem = Server.System<KsExtractionRuleSystem>();
        var timeIndex = IndexOf<KsRaidResponseTimeRemaining>(response);
        var remaining = ((KsRaidResponseTimeRemaining) response.Triggers[timeIndex]).Remaining;
        var rift = response.Telegraph!.Value;

        Assert.That(remaining - TimeSpan.FromSeconds(10), Is.GreaterThan(response.MinRemaining), "precondition: the time trigger comes while there is time for a response");
        Assert.That(powerSystem.IsPowered(mapUid), Is.True, "precondition: the facility has power");

        await RunSeconds((float) response.CheckInterval.TotalSeconds * 4f);
        Assert.That(Probe.Triggered, Is.Empty, "nothing should set the response off while no trigger is met");

        await Server.WaitPost(() => ruleSystem.TrySetTimeRemaining((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid)), remaining - TimeSpan.FromSeconds(10)));
        await WaitFor(() => Probe.Triggered.Count > 0, (float) response.CheckInterval.TotalSeconds + SlackSeconds, "the time trigger should set the response off");
        Assert.That(Probe.Triggered[0].TriggerIndex, Is.EqualTo(timeIndex), "the time trigger should be the one that fired");

        await Server.WaitAssertion(() =>
        {
            Assert.That(OnMap(mapUid, rift), Is.Empty, "no rift should open before the delay is up");
            Assert.That(powerSystem.IsPowered(mapUid), Is.True, "the power should stay on until the delay is up");
        });

        await WaitFor(() => state.Phase == KsRaidResponsePhase.Inbound, (float) response.Delay.TotalSeconds + SlackSeconds, "the rifts should open after the delay");
        await Pair.RunTicksSync(SettleTicks);
        await Server.WaitAssertion(() =>
        {
            Assert.That(state.Sites, Has.Count.EqualTo(response.SquadCount), "a site for each squad");
            Assert.That(OnMap(mapUid, rift), Has.Count.EqualTo(response.SquadCount), "a rift should open at each site");
            Assert.That(OnMap(mapUid, _responder), Is.Empty, "nobody should come through before the rifts have been open their time");
            Assert.That(state.PowerCut, Is.EqualTo(KsRaidResponsePowerCut.Cut), "the response should cut the live power");
            Assert.That(powerSystem.IsPowered(mapUid), Is.False, "the facility should have lost its power");
        });

        // Someone steps onto a tile picked for a member while the rifts are open.
        var blockedTile = state.Sites[0].Tiles[0];
        await Server.WaitPost(() => SEntMan.SpawnEntity(_mob, TileCoordinates(mapUid, blockedTile)));

        await WaitFor(() => Probe.Inserted.Count > 0, (float) response.TelegraphTime.TotalSeconds + SlackSeconds, "the squads should come through");
        await Pair.RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(OnMap(mapUid, rift), Is.Empty, "the rifts should close as the squads come through");
            Assert.That(Probe.Inserted[0].Squads, Is.EqualTo(response.SquadCount));
            Assert.That(Probe.Inserted[0].Members, Is.EqualTo(response.SquadCount * response.Squad.Count));
            Assert.That(OnMap(mapUid, _responder), Has.Count.EqualTo(response.SquadCount * response.Squad.Count), "a squad of the rule's size at each site");
            Assert.That(state.Squads, Has.Count.EqualTo(response.SquadCount));
            for (var squad = 0; squad < state.Squads.Count; squad++)
            {
                var tiles = state.Squads[squad].Members.Select(memberUid => TileOf(mapUid, memberUid)).ToList();
                var anchor = state.Sites[squad].Anchor;
                Assert.That(tiles, Is.Unique, "every member should have a tile of its own");
                Assert.That(tiles, Has.None.EqualTo(blockedTile), "no member should come in on a tile someone stepped onto since");
                Assert.That(tiles.All(tile => Math.Max(Math.Abs(tile.X - anchor.X), Math.Abs(tile.Y - anchor.Y)) <= response.SquadSpread), Is.True,
                    "every member should come in at its site");
            }
        });

        // Once a raid: nothing more comes, whatever else is met.
        await Server.WaitPost(() => ruleSystem.TrySetTimeRemaining((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid)), remaining - TimeSpan.FromSeconds(20)));
        await RunSeconds(TotalWait(response));
        Assert.That(Probe.Triggered, Has.Count.EqualTo(1), "the response should be set off once a raid");
        Assert.That(Probe.Inserted, Has.Count.EqualTo(1), "the squads should come once a raid");
        Assert.That(OnMap(mapUid, _responder), Has.Count.EqualTo(response.SquadCount * response.Squad.Count), "no more should come");
    }

    [Test]
    public async Task ATriggerTooLateInTheRaidGetsNoResponse()
    {
        var (ruleUid, mapUid) = await StartRaid(_rule);
        var response = SComp<KsRaidResponseComponent>(ruleUid);
        var ruleSystem = Server.System<KsExtractionRuleSystem>();

        // Under the time trigger, and under the least time a response is sent with.
        var late = response.MinRemaining - TimeSpan.FromSeconds(5);
        Assert.That(late, Is.GreaterThan(TimeSpan.FromSeconds(TotalWait(response))), "precondition: the raid lasts past when a response would arrive");

        await Server.WaitPost(() => ruleSystem.TrySetTimeRemaining((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid)), late));
        await RunSeconds(TotalWait(response));

        Assert.That(Probe.Triggered, Is.Empty, "a trigger this late should send nothing");
        Assert.That(OnMap(mapUid, _responder), Is.Empty, "nobody should come");
        Assert.That(SComp<KsRaidResponseStateComponent>(mapUid).Phase, Is.EqualTo(KsRaidResponsePhase.Off), "the response should be off for the raid");
        Assert.That(Server.System<KsRaidPowerSystem>().IsPowered(mapUid), Is.True, "the power should not be cut");
    }

    [Test]
    public async Task AContractorInTheCoreSetsItOff()
    {
        var (ruleUid, mapUid) = await StartRaid(_rule);
        var response = SComp<KsRaidResponseComponent>(ruleUid);
        var zoneIndex = IndexOf<KsRaidResponseZoneEntered>(response);
        var contractorUid = await DeployContractor(_mob);
        var checkSeconds = (float) response.CheckInterval.TotalSeconds * 3f;

        EntityUid strangerUid = default;
        await Server.WaitPost(() =>
        {
            strangerUid = SEntMan.SpawnEntity(_mob, TileCoordinates(mapUid, CoreTile(mapUid)));
        });

        await RunSeconds(checkSeconds);
        Assert.That(Probe.Triggered, Is.Empty, "a contractor at the insertion and someone else in the core should set nothing off");

        await Server.WaitPost(() => Teleport(contractorUid, TileCoordinates(mapUid, CoreTile(mapUid))));
        await WaitFor(() => Probe.Triggered.Count > 0, checkSeconds, "a contractor in the core should set the response off");
        Assert.That(Probe.Triggered[0].TriggerIndex, Is.EqualTo(zoneIndex));
        Assert.That(SEntMan.EntityExists(strangerUid), Is.True);
    }

    [Test]
    public async Task TakingCoreLootSetsItOff()
    {
        var (ruleUid, mapUid) = await StartRaid(_rule);
        var response = SComp<KsRaidResponseComponent>(ruleUid);
        var itemIndex = IndexOf<KsRaidResponseItemTaken>(response);
        var contractorUid = await DeployContractor(HumanPrototype);
        var handsSystem = Server.System<SharedHandsSystem>();

        EntityUid shallowLootUid = default;
        EntityUid deepLootUid = default;
        await Server.WaitAssertion(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(mapUid);
            var tileZone = SComp<KsRaidResponseStateComponent>(mapUid).TileZone;
            var loot = OnMap(mapUid, _loot);
            shallowLootUid = loot.FirstOrDefault(uid => tileZone.GetValueOrDefault(TileOf(mapUid, uid), -1) == 0);
            deepLootUid = loot.FirstOrDefault(uid => tileZone.GetValueOrDefault(TileOf(mapUid, uid), -1) == raidMap.DeepestZone);
            Assert.That(shallowLootUid.IsValid() && deepLootUid.IsValid(), Is.True, "precondition: loot lies in the outer zone and in the core");
        });

        await Server.WaitPost(() =>
        {
            Teleport(contractorUid, SComp<TransformComponent>(shallowLootUid).Coordinates);
            Assert.That(handsSystem.TryPickupAnyHand(contractorUid, shallowLootUid), Is.True, "precondition: the contractor picks the outer loot up");
        });

        await RunSeconds(1f);
        Assert.That(Probe.Triggered, Is.Empty, "loot from the outer zone should set nothing off");

        await Server.WaitPost(() =>
        {
            Teleport(contractorUid, SComp<TransformComponent>(deepLootUid).Coordinates);
            Assert.That(handsSystem.TryPickupAnyHand(contractorUid, deepLootUid), Is.True, "precondition: the contractor picks the core loot up");
        });

        await RunSeconds(0.5f);
        Assert.That(Probe.Triggered, Has.Count.EqualTo(1), "taking loot from the core should set the response off");
        Assert.That(Probe.Triggered[0].TriggerIndex, Is.EqualTo(itemIndex));
    }

    private static readonly EntProtoId BoxPrototype = "BoxCardboard";

    /// <summary>
    ///     Core loot taken without picking it up itself: put in a box on the floor, which a contractor then picks up; or
    ///         moved out of the core loose (thrown, kicked, pulled out in a locker). The box lying on the floor with the
    ///         loot in it sets nothing off.
    /// </summary>
    [Test]
    public async Task TakingCoreLootOtherwiseSetsItOff([Values] bool inABox)
    {
        var (ruleUid, mapUid) = await StartRaid(_rule);
        var response = SComp<KsRaidResponseComponent>(ruleUid);
        var itemIndex = IndexOf<KsRaidResponseItemTaken>(response);
        var contractorUid = await DeployContractor(HumanPrototype);

        EntityUid shallowLootUid = default;
        EntityUid deepLootUid = default;
        await Server.WaitAssertion(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(mapUid);
            var tileZone = SComp<KsRaidResponseStateComponent>(mapUid).TileZone;
            var loot = OnMap(mapUid, _loot);
            shallowLootUid = loot.FirstOrDefault(uid => tileZone.GetValueOrDefault(TileOf(mapUid, uid), -1) == 0);
            deepLootUid = loot.FirstOrDefault(uid => tileZone.GetValueOrDefault(TileOf(mapUid, uid), -1) == raidMap.DeepestZone);
            Assert.That(shallowLootUid.IsValid() && deepLootUid.IsValid(), Is.True, "precondition: loot lies in the outer zone and in the core");
        });

        if (!inABox)
        {
            await Server.WaitPost(() => Teleport(deepLootUid, SComp<TransformComponent>(shallowLootUid).Coordinates));
            await RunSeconds(0.5f);
            Assert.That(Probe.Triggered, Has.Count.EqualTo(1), "core loot moved out of the core should set the response off");
            Assert.That(Probe.Triggered[0].TriggerIndex, Is.EqualTo(itemIndex));
            return;
        }

        EntityUid boxUid = default;
        await Server.WaitPost(() =>
        {
            boxUid = SEntMan.SpawnEntity(BoxPrototype, SComp<TransformComponent>(deepLootUid).Coordinates);
            var storageComponent = SComp<Content.Shared.Storage.StorageComponent>(boxUid);
            Assert.That(SEntMan.System<Robust.Shared.Containers.SharedContainerSystem>().Insert(deepLootUid, storageComponent.Container), Is.True,
                "precondition: the core loot goes in the box");
        });

        await RunSeconds(1f);
        Assert.That(Probe.Triggered, Is.Empty, "core loot put in a box on the floor of the core should set nothing off yet");

        await Server.WaitPost(() =>
        {
            Teleport(contractorUid, SComp<TransformComponent>(boxUid).Coordinates);
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(contractorUid, boxUid), Is.True, "precondition: the contractor picks the box up");
        });

        await RunSeconds(0.5f);
        Assert.That(Probe.Triggered, Has.Count.EqualTo(1), "picking up a box with core loot in it should set the response off");
        Assert.That(Probe.Triggered[0].TriggerIndex, Is.EqualTo(itemIndex));
    }

    [Test]
    public async Task GarrisonDeathsCountOnceEachAndOnlyByContractors()
    {
        var (ruleUid, mapUid) = await StartRaid(_rule);
        var response = SComp<KsRaidResponseComponent>(ruleUid);
        var killedIndex = IndexOf<KsRaidResponseGarrisonKilled>(response);
        var count = ((KsRaidResponseGarrisonKilled) response.Triggers[killedIndex]).Count;
        Assert.That(count, Is.EqualTo(2), "precondition: the test rule's garrison trigger takes two deaths");

        var contractorUid = await DeployContractor(_mob);
        var mobStateSystem = Server.System<MobStateSystem>();

        EntityUid firstUid = default;
        EntityUid secondUid = default;
        EntityUid bystanderUid = default;
        await Server.WaitPost(() =>
        {
            var coordinates = SComp<TransformComponent>(contractorUid).Coordinates;
            firstUid = SEntMan.SpawnEntity(_garrison, coordinates);
            secondUid = SEntMan.SpawnEntity(_garrison, coordinates);
            bystanderUid = SEntMan.SpawnEntity(_bystander, coordinates);
        });

        async Task Kill(EntityUid uid, EntityUid? originUid)
        {
            await Server.WaitPost(() =>
            {
                mobStateSystem.ChangeMobState(uid, MobState.Alive);
                mobStateSystem.ChangeMobState(uid, MobState.Dead, origin: originUid);
            });

            await Pair.RunTicksSync(1);
        }

        await Kill(bystanderUid, contractorUid);
        await Kill(firstUid, null);
        await Kill(secondUid, null);
        Assert.That(Probe.Triggered, Is.Empty, "an unlisted faction and deaths nobody caused should count for nothing");

        await Kill(firstUid, contractorUid);
        await Kill(firstUid, contractorUid);
        Assert.That(Probe.Triggered, Is.Empty, "the same mob killed twice should make one death of the two");

        await Kill(secondUid, contractorUid);
        Assert.That(Probe.Triggered, Has.Count.EqualTo(1), "the second of the garrison killed by a contractor should set the response off");
        Assert.That(Probe.Triggered[0].TriggerIndex, Is.EqualTo(killedIndex));
    }

    /// <summary>
    ///     A death counts for the garrison trigger only when its killer is a contractor still present (alive or critical, a
    ///         player attached), not one in the set that has since died: the same reader as the other triggers.
    /// </summary>
    [Test]
    public async Task GarrisonDeathsByAContractorNoLongerPresentDoNotCount()
    {
        var (ruleUid, _) = await StartRaid(_rule);
        var killedIndex = IndexOf<KsRaidResponseGarrisonKilled>(SComp<KsRaidResponseComponent>(ruleUid));
        var contractorUid = await DeployContractor(_mob);
        var mobStateSystem = Server.System<MobStateSystem>();
        var garrison = new List<EntityUid>();

        await Server.WaitPost(() =>
        {
            var coordinates = SComp<TransformComponent>(contractorUid).Coordinates;
            garrison.Add(SEntMan.SpawnEntity(_garrison, coordinates));
            garrison.Add(SEntMan.SpawnEntity(_garrison, coordinates));
            mobStateSystem.ChangeMobState(contractorUid, MobState.Dead);
        });

        foreach (var garrisonUid in garrison)
        {
            await Server.WaitPost(() => mobStateSystem.ChangeMobState(garrisonUid, MobState.Dead, origin: contractorUid));
            await Pair.RunTicksSync(1);
        }

        Assert.That(Probe.Triggered, Is.Empty, "deaths caused by a contractor who is no longer present should count for nothing");

        // Present again, the same two killed afresh count.
        await Server.WaitPost(() => mobStateSystem.ChangeMobState(contractorUid, MobState.Alive));
        foreach (var garrisonUid in garrison)
        {
            await Server.WaitPost(() =>
            {
                mobStateSystem.ChangeMobState(garrisonUid, MobState.Alive);
                mobStateSystem.ChangeMobState(garrisonUid, MobState.Dead, origin: contractorUid);
            });
            await Pair.RunTicksSync(1);
        }

        Assert.That(Probe.Triggered, Has.Count.EqualTo(1), "and a present contractor's kills count");
        Assert.That(Probe.Triggered[0].TriggerIndex, Is.EqualTo(killedIndex));
    }

    [Test]
    public async Task LosingThePowerSetsItOffAndADeadPlantIsLeftAlone()
    {
        var (ruleUid, mapUid) = await StartRaid(_rule);
        var response = SComp<KsRaidResponseComponent>(ruleUid);
        var powerIndex = IndexOf<KsRaidResponsePowerLost>(response);
        var power = SComp<KsRaidPowerComponent>(mapUid);
        var state = SComp<KsRaidResponseStateComponent>(mapUid);
        var powerSystem = Server.System<KsRaidPowerSystem>();

        Assert.That(powerSystem.IsPowered(mapUid), Is.True, "precondition: the facility has power");

        // Sabotage at the injector: the generator itself stays on.
        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(power.Injector!.Value, false));
        await WaitFor(() => Probe.Triggered.Count > 0, SlackSeconds, "losing the power should set the response off");
        Assert.That(Probe.Triggered[0].TriggerIndex, Is.EqualTo(powerIndex));

        await WaitFor(() => state.Phase == KsRaidResponsePhase.Inbound, (float) response.Delay.TotalSeconds + SlackSeconds, "the rifts should open after the delay");
        Assert.That(state.PowerCut, Is.EqualTo(KsRaidResponsePowerCut.AlreadyDown), "power already down should be left as it is");
        Assert.That(SComp<KsPowerSwitchComponent>(power.Generator!.Value).On, Is.True, "the generator should not be switched off when the power is down already");
        Assert.That(Probe.Triggered, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task WithNoTriggerNothingComes()
    {
        var (ruleUid, mapUid) = await StartRaid(_quietRule);
        var response = SComp<KsRaidResponseComponent>(ruleUid);
        var power = SComp<KsRaidPowerComponent>(mapUid);
        var contractorUid = await DeployContractor(_mob);

        // Everything a trigger could have been set to.
        await Server.WaitPost(() =>
        {
            Teleport(contractorUid, TileCoordinates(mapUid, CoreTile(mapUid)));
            Server.System<KsPowerSwitchSystem>().SetOn(power.Injector!.Value, false);
            Server.System<KsExtractionRuleSystem>().TrySetTimeRemaining((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid)), response.MinRemaining + TimeSpan.FromSeconds(TotalWait(response) * 2f));
        });

        await RunSeconds(TotalWait(response));
        Assert.That(Probe.Triggered, Is.Empty, "with no trigger, nothing should set the response off");
        Assert.That(OnMap(mapUid, _responder), Is.Empty, "nobody should come");
        Assert.That(SComp<KsRaidResponseStateComponent>(mapUid).Phase, Is.EqualTo(KsRaidResponsePhase.Armed));
    }

    [Test]
    public async Task SitesKeepThePlacementRules()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await WaitForRaid(ruleUid);
        var response = SComp<KsRaidResponseComponent>(ruleUid);
        var responseSystem = Server.System<KsRaidResponseSystem>();
        var ruleSystem = Server.System<KsExtractionRuleSystem>();
        var examineSystem = Server.System<ExamineSystemShared>();
        var turfSystem = Server.System<TurfSystem>();
        var transformSystem = Server.System<SharedTransformSystem>();

        foreach (var seed in Seeds)
        {
            await Server.WaitPost(() =>
            {
                var rule = SComp<KsExtractionRuleComponent>(ruleUid);
                Assert.That(ruleSystem.TryForceRegenerate((ruleUid, rule), theme: null, seed, out _), Is.True);
            });

            var mapUid = await WaitForRaid(ruleUid);
            var contractorUid = await DeployContractor(_mob);

            List<KsRaidResponseSite> sites = new();
            await Server.WaitAssertion(() =>
            {
                var raidMap = SComp<KsRaidMapComponent>(mapUid);
                var state = SComp<KsRaidResponseStateComponent>(mapUid);
                var grid = SComp<MapGridComponent>(raidMap.GridUid);
                var contractorPosition = transformSystem.GetWorldPosition(contractorUid);
                var centre = new Vector2(state.Centre.X + 0.5f, state.Centre.Y + 0.5f);

                sites = responseSystem.PickSites(mapUid);
                Assert.That(sites, Has.Count.EqualTo(response.SquadCount), $"seed {seed}: a site for each squad");

                foreach (var site in sites)
                {
                    var room = raidMap.Rooms.First(candidate => candidate.Tiles.Contains(site.Anchor));
                    Assert.That(room.Role, Is.EqualTo(KsRaidRoomRole.Outer), $"seed {seed}: sites should be outside the core");
                    Assert.That(site.Tiles, Has.Count.EqualTo(response.Squad.Count), $"seed {seed}: a tile for every member");
                    Assert.That(site.Tiles, Is.Unique);
                    foreach (var tile in site.Tiles)
                    {
                        Assert.That(room.Tiles, Does.Contain(tile), $"seed {seed}: members should stand in the site's room");
                        Assert.That(Math.Max(Math.Abs(tile.X - site.Anchor.X), Math.Abs(tile.Y - site.Anchor.Y)), Is.LessThanOrEqualTo(response.SquadSpread));
                        Assert.That(raidMap.Distance[tile], Is.GreaterThanOrEqualTo(response.MinInsertionDistance), $"seed {seed}: sites should be far from the insertions");
                        Assert.That(turfSystem.IsTileBlocked(raidMap.GridUid, tile, CollisionGroup.MobMask, grid: grid), Is.False, $"seed {seed}: members should land on free tiles");
                        foreach (var extractionTile in raidMap.ExtractionTiles)
                        {
                            Assert.That(Math.Max(Math.Abs(tile.X - extractionTile.X), Math.Abs(tile.Y - extractionTile.Y)), Is.GreaterThanOrEqualTo(response.ExtractionClearance), $"seed {seed}: sites should keep clear of extraction points");
                        }

                        var tilePosition = SEntMan.System<SharedMapSystem>().GridTileToWorldPos(raidMap.GridUid, grid, tile);
                        Assert.That((tilePosition - contractorPosition).Length(), Is.GreaterThanOrEqualTo(response.ContractorClearance), $"seed {seed}: sites should keep clear of contractors");
                    }

                    var anchorCoordinates = transformSystem.ToMapCoordinates(TileCoordinates(mapUid, site.Anchor));
                    Assert.That(examineSystem.InRangeUnOccluded(contractorUid, anchorCoordinates, response.ContractorSightRange), Is.False, $"seed {seed}: no contractor should see a site");
                }

                for (var first = 0; first < sites.Count; first++)
                {
                    for (var second = first + 1; second < sites.Count; second++)
                    {
                        var firstBearing = (new Vector2(sites[first].Anchor.X + 0.5f, sites[first].Anchor.Y + 0.5f) - centre).ToAngle();
                        var secondBearing = (new Vector2(sites[second].Anchor.X + 0.5f, sites[second].Anchor.Y + 0.5f) - centre).ToAngle();
                        Assert.That(Math.Abs(Angle.ShortestDistance(firstBearing, secondBearing).Degrees), Is.GreaterThanOrEqualTo(response.MinSeparation.Degrees - 0.01),
                            $"seed {seed}: sites should be on different sides of the centre");
                    }
                }

                var again = responseSystem.PickSites(mapUid);
                Assert.That(again.Select(site => site.Anchor), Is.EqualTo(sites.Select(site => site.Anchor)), $"seed {seed}: the same raid should give the same sites");
            });

            // A mob standing where a member would land is stepped round.
            var takenTile = sites[0].Tiles[^1];
            await Server.WaitPost(() => SEntMan.SpawnEntity(_bystander, TileCoordinates(mapUid, takenTile)));
            await Pair.RunTicksSync(1);
            await Server.WaitAssertion(() =>
            {
                var moved = responseSystem.PickSites(mapUid);
                Assert.That(moved.SelectMany(site => site.Tiles), Does.Not.Contain(takenTile), $"seed {seed}: nobody should be sent onto a tile a mob stands on");
            });
        }
    }

    [Test]
    public async Task SquadsAreSentToTheCentreAndHoldItOnceThere()
    {
        var (ruleUid, mapUid) = await StartRaid(_rule);
        var response = SComp<KsRaidResponseComponent>(ruleUid);
        var state = SComp<KsRaidResponseStateComponent>(mapUid);
        var transformSystem = Server.System<SharedTransformSystem>();
        var key = NpcSensorSystem.DisturbanceCoordinatesSensorKey;
        var checkSeconds = (float) response.CheckInterval.TotalSeconds * 3f;

        await Server.WaitPost(() => Assert.That(Server.System<KsRaidResponseSystem>().TryFire(mapUid), Is.True));
        await WaitFor(() => Probe.Inserted.Count > 0, TotalWait(response), "the squads should come through");
        await RunSeconds(checkSeconds);

        var centre = default(MapCoordinates);
        await Server.WaitPost(() => centre = transformSystem.ToMapCoordinates(TileCoordinates(mapUid, state.Centre)));

        bool IsOrderedToTheCentre(EntityUid memberUid)
        {
            return SComp<NpcSensorsComponent>(memberUid).AggregatedEffects.TryGetValue(key, out var value)
                   && value is EntityCoordinates coordinates
                   && (transformSystem.ToMapCoordinates(coordinates).Position - centre.Position).Length() <= 1f;
        }

        void ClearOrders()
        {
            foreach (var squad in state.Squads)
            {
                foreach (var memberUid in squad.Members)
                {
                    SComp<NpcSensorsComponent>(memberUid).AggregatedEffects.Remove(key);
                }
            }
        }

        var allMembers = state.Squads.SelectMany(squad => squad.Members).ToList();
        Assert.That(allMembers, Has.Count.EqualTo(response.SquadCount * response.Squad.Count));
        Assert.That(allMembers.All(IsOrderedToTheCentre), Is.True, "every member should be told to make for the centre");
        Assert.That(allMembers.Any(uid => SEntMan.HasComponent<NpcHomeComponent>(uid)), Is.False, "on the way, nobody should be leashed");

        // Told again while on the way.
        await Server.WaitPost(ClearOrders);
        await RunSeconds((float) response.ReorderInterval.TotalSeconds + checkSeconds);
        Assert.That(allMembers.All(IsOrderedToTheCentre), Is.True, "the order should be given again while they are on the way");

        // One of the first squad gets there: that squad holds the centre, the other keeps coming.
        var arrived = state.Squads[0].Members;
        var underway = state.Squads[1].Members;
        await Server.WaitPost(() => Teleport(arrived[0], TileCoordinates(mapUid, state.Centre)));
        await RunSeconds(checkSeconds);
        Assert.That(arrived.All(uid => SEntMan.HasComponent<NpcHomeComponent>(uid)), Is.True, "a squad at the centre should be given the garrison's home");
        Assert.That(underway.Any(uid => SEntMan.HasComponent<NpcHomeComponent>(uid)), Is.False, "a squad still on the way should not");

        await Server.WaitPost(ClearOrders);
        await RunSeconds((float) response.ReorderInterval.TotalSeconds + checkSeconds);
        Assert.That(arrived.Any(IsOrderedToTheCentre), Is.False, "a squad at the centre should not be ordered there again");
        Assert.That(underway.All(IsOrderedToTheCentre), Is.True, "a squad on the way should still be");
    }
}
