#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Fluids.EntitySystems;
using Content.Server.Medical.SuitSensors;
using Content.Shared._KS14.Atmos.Piping.Unary;
using Content.Shared._KS14.Timing;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Piping.Unary.Components;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Body.Events;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids.Components;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Medical.SuitSensors;
using Content.Shared.Metabolism;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Slippery;
using Content.Shared.Tools.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Networking;

/// <summary>
///     Components that are no longer dirtied when nothing they send has changed: the client still gets what does change.
/// </summary>
[TestOf(typeof(KsSchedule))]
public sealed class KsDirtyStateTest : GameTest
{
    private static readonly ProtoId<ReagentPrototype> WaterReagent = "Water";
    private static readonly ProtoId<ReagentPrototype> LubeReagent = "SpaceLube";

    private readonly EntProtoId _regenerator = "KsDirtyTestRegenerator";
    private readonly EntProtoId _welder = "Welder";
    private readonly EntProtoId _drain = "FloorDrain";
    private readonly EntProtoId _mob = "MobHuman";
    private readonly EntProtoId _canister = "AirCanister";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsDirtyTestRegenerator
  components:
  - type: Solution
    solution:
      maxVol: 10000
  - type: SolutionRegeneration
    generated:
      reagents:
      - ReagentId: Water
        Quantity: 1
";

    private async Task<EntityUid> SpawnOnTestMap(EntProtoId prototype)
    {
        EntityUid uid = default;
        await Server.WaitPost(() => uid = SEntMan.SpawnEntity(prototype, TestMap!.GridCoords));
        await RunTicksSync(5);
        return uid;
    }

    /// <summary>The client's "next" time is a point of the server's schedule, at the interval the client holds.</summary>
    private static void AssertSameSchedule(TimeSpan server, TimeSpan client, TimeSpan interval, string name)
    {
        Assert.That((server - client).Ticks % interval.Ticks, Is.Zero,
            $"{name}: the client's schedule point {client} is off the server's ({server}, every {interval}).");
    }

    [Test]
    public async Task TestTimersAreNotSentButClientStaysOnSchedule()
    {
        await Pair.CreateTestMap();
        var regeneratorUid = await SpawnOnTestMap(_regenerator);
        var welderUid = await SpawnOnTestMap(_welder);
        var drainUid = await SpawnOnTestMap(_drain);
        var mobUid = await SpawnOnTestMap(_mob);

        await Server.WaitPost(() => SEntMan.System<ItemToggleSystem>().TryActivate(welderUid));

        var interval = SComp<SolutionRegenerationComponent>(regeneratorUid).Duration;
        await RunSeconds((float) interval.TotalSeconds * 5.5f);

        var regenerationModified = SComp<SolutionRegenerationComponent>(regeneratorUid).LastModifiedTick;
        var welderModified = SComp<WelderComponent>(welderUid).LastModifiedTick;
        var drainModified = SComp<DrainComponent>(drainUid).LastModifiedTick;

        await RunSeconds((float) interval.TotalSeconds * 4f);
        await RunUntilSynced();

        using var scope = Assert.EnterMultipleScope();
        Assert.That(SComp<SolutionRegenerationComponent>(regeneratorUid).LastModifiedTick, Is.EqualTo(regenerationModified), "Regeneration was dirtied by its timer.");
        Assert.That(SComp<WelderComponent>(welderUid).LastModifiedTick, Is.EqualTo(welderModified), "The welder was dirtied by its timer.");
        Assert.That(SComp<DrainComponent>(drainUid).LastModifiedTick, Is.EqualTo(drainModified), "The drain was dirtied by its timer.");
        // Bloodstreams send single fields, so look at the field: the client's copy of an unsent timer stays where it was.
        var bloodstream = SComp<BloodstreamComponent>(mobUid);
        var clientBloodstream = CComp<BloodstreamComponent>(ToClientUid(mobUid));
        Assert.That(clientBloodstream.NextUpdate, Is.LessThan(bloodstream.NextUpdate), "The bloodstream's timer was sent.");
        AssertSameSchedule(bloodstream.NextUpdate, clientBloodstream.NextUpdate, bloodstream.AdjustedUpdateInterval, "bloodstream");

        // A client that fired on every tick past its stale point would be far ahead of the server.
        var serverVolume = SComp<SolutionComponent>(regeneratorUid).Solution.Volume;
        var clientVolume = CComp<SolutionComponent>(ToClientUid(regeneratorUid)).Solution.Volume;
        Assert.That(serverVolume, Is.GreaterThan(FixedPoint2.New(5)), "Nothing regenerated, so this proves nothing.");
        Assert.That((float) clientVolume, Is.EqualTo((float) serverVolume).Within(2f), "The client's predicted regeneration has drifted from the server's.");

        var clientRegeneration = CComp<SolutionRegenerationComponent>(ToClientUid(regeneratorUid));
        AssertSameSchedule(SComp<SolutionRegenerationComponent>(regeneratorUid).NextRegenTime, clientRegeneration.NextRegenTime, interval, "regeneration");
        var welder = SComp<WelderComponent>(welderUid);
        AssertSameSchedule(welder.NextUpdate, CComp<WelderComponent>(ToClientUid(welderUid)).NextUpdate, welder.WelderUpdateTimer, "welder");
        var drain = SComp<DrainComponent>(drainUid);
        AssertSameSchedule(drain.NextUpdate, CComp<DrainComponent>(ToClientUid(drainUid)).NextUpdate, drain.DrainInterval, "drain");
    }

    [Test]
    public async Task TestChangedIntervalReachesClientWithItsSchedulePoint()
    {
        await Pair.CreateTestMap();
        var mobUid = await SpawnOnTestMap(_mob);
        var baseInterval = SComp<BloodstreamComponent>(mobUid).AdjustedUpdateInterval;

        // One firing, so the client's old point is an odd number of old intervals behind the server's.
        await RunSeconds((float) baseInterval.TotalSeconds * 1.5f);
        await Server.WaitPost(() =>
        {
            var ev = new ApplyMetabolicMultiplierEvent(2f);
            SEntMan.EventBus.RaiseLocalEvent(mobUid, ref ev);
        });
        await RunTicksSync(10);
        await RunUntilSynced();

        var server = SComp<BloodstreamComponent>(mobUid);
        var client = CComp<BloodstreamComponent>(ToClientUid(mobUid));
        Assert.That(client.AdjustedUpdateInterval, Is.EqualTo(server.AdjustedUpdateInterval).And.EqualTo(baseInterval * 2));
        AssertSameSchedule(server.NextUpdate, client.NextUpdate, server.AdjustedUpdateInterval, "bloodstream");
    }

    [Test]
    public async Task TestMetabolismReachesClientOnlyWhenSomethingChanges()
    {
        await Pair.CreateTestMap();
        var mobUid = await SpawnOnTestMap(_mob);
        await RunSeconds(3f);

        var solutions = SEntMan.System<SharedSolutionContainerSystem>();
        Entity<SolutionComponent> blood = default;
        await Server.WaitPost(() =>
        {
            Assert.That(solutions.TryGetSolution(mobUid, BloodstreamComponent.DefaultBloodSolutionName, out var found, out _));
            blood = found!.Value;
        });

        var modified = blood.Comp!.LastModifiedTick;
        await RunSeconds(5f);
        Assert.That(blood.Comp.LastModifiedTick, Is.EqualTo(modified), "A bloodstream holding only blood was dirtied by metabolism.");

        await Server.WaitPost(() => solutions.TryAddReagent(blood, "Ethanol", FixedPoint2.New(20), out _));
        await RunTicksSync(5);
        var added = blood.Comp.LastModifiedTick;
        await RunSeconds(5f);
        await RunUntilSynced();

        var serverEthanol = blood.Comp.Solution.GetTotalPrototypeQuantity("Ethanol");
        Assert.That(blood.Comp.LastModifiedTick, Is.GreaterThan(added), "Nothing was metabolised, so this proves nothing.");
        var clientEthanol = CComp<SolutionComponent>(ToClientUid(blood.Owner)).Solution.GetTotalPrototypeQuantity("Ethanol");
        Assert.That((float) clientEthanol, Is.EqualTo((float) serverEthanol).Within(1.5f), "The client did not get what was metabolised.");
    }

    [Test]
    public async Task TestThirstThresholdReachesClient()
    {
        await Pair.CreateTestMap();
        var mobUid = await SpawnOnTestMap(_mob);

        await Server.WaitPost(() =>
        {
            var thirst = SComp<ThirstComponent>(mobUid);
            SEntMan.System<ThirstSystem>().SetThirst(mobUid, thirst, thirst.ThirstThresholds[ThirstThreshold.Parched] + thirst.BaseDecayRate * 2f);
        });
        await RunSeconds(8f);
        await RunUntilSynced();

        var server = SComp<ThirstComponent>(mobUid);
        var client = CComp<ThirstComponent>(ToClientUid(mobUid));
        Assert.That(server.CurrentThirstThreshold, Is.EqualTo(ThirstThreshold.Parched), "The decay did not cross the threshold, so this proves nothing.");
        using var scope = Assert.EnterMultipleScope();
        Assert.That(client.CurrentThirstThreshold, Is.EqualTo(server.CurrentThirstThreshold));
        Assert.That(client.CurrentThirst, Is.EqualTo(server.CurrentThirst).Within(server.BaseDecayRate * 8f));

        var modified = server.LastModifiedTick;
        await RunSeconds(4f);
        Assert.That(server.LastModifiedTick, Is.EqualTo(modified), "Thirst was dirtied by decay alone.");
    }

    [Test]
    public async Task TestSuitSensorStationChangeReachesClient()
    {
        await Pair.CreateTestMap();
        var sensorUid = await SpawnOnTestMap("ClothingUniformJumpsuitColorGrey");
        var otherUid = await SpawnOnTestMap(_regenerator);

        await Server.WaitPost(() =>
        {
            var sensor = SComp<SuitSensorComponent>(sensorUid);
            // There is no station here, so asking again must clear this.
#pragma warning disable RA0002 // a station the system would never leave there
            sensor.StationId = otherUid;
#pragma warning restore RA0002
            SEntMan.Dirty(sensorUid, sensor);
        });
        await RunTicksSync(10);
        Assert.That(CComp<SuitSensorComponent>(ToClientUid(sensorUid)).StationId, Is.Not.Null);

        var system = SEntMan.System<SuitSensorSystem>();
        await Server.WaitPost(() => system.CheckSensorAssignedStation((sensorUid, SComp<SuitSensorComponent>(sensorUid))));
        await RunTicksSync(10);
        await RunUntilSynced();
        Assert.That(CComp<SuitSensorComponent>(ToClientUid(sensorUid)).StationId, Is.Null, "The client kept the old station.");

        var modified = SComp<SuitSensorComponent>(sensorUid).LastModifiedTick;
        await RunTicksSync(5);
        await Server.WaitPost(() => system.CheckSensorAssignedStation((sensorUid, SComp<SuitSensorComponent>(sensorUid))));
        Assert.That(SComp<SuitSensorComponent>(sensorUid).LastModifiedTick, Is.EqualTo(modified), "An unchanged station was dirtied.");
    }

    [Test]
    public async Task TestCanisterOverlayReachesClientOnlyWhenChanged()
    {
        await Pair.CreateTestMap();
        var canisterUid = await SpawnOnTestMap(_canister);
        var system = SEntMan.System<GasCanisterOverlayDataSystem>();

        void Update() => system.UpdateCanisterAppearance(canisterUid, SComp<GasCanisterComponent>(canisterUid));

        await Server.WaitPost(() =>
        {
            SComp<GasCanisterComponent>(canisterUid).Air.AdjustMoles(Gas.Plasma, 500f);
            Update();
        });
        await RunTicksSync(10);
        await RunUntilSynced();

        var server = SComp<GasCanisterOverlayComponent>(canisterUid);
        var client = CComp<GasCanisterOverlayComponent>(ToClientUid(canisterUid));
        using var scope = Assert.EnterMultipleScope();
        Assert.That(client.NetworkedMoles, Is.EqualTo(server.NetworkedMoles));
        Assert.That(client.AppearanceGasPercentages, Is.EqualTo(server.AppearanceGasPercentages));

        var modified = server.LastModifiedTick;
        await RunTicksSync(5);
        await Server.WaitPost(Update);
        Assert.That(server.LastModifiedTick, Is.EqualTo(modified), "An unchanged canister was dirtied.");
    }

    [Test]
    public async Task TestPuddleSlipperinessReachesClient()
    {
        await Pair.CreateTestMap();
        EntityUid puddleUid = default;
        await Server.WaitPost(() =>
        {
            var spilled = new Solution(WaterReagent.Id, FixedPoint2.New(30));
            Assert.That(SEntMan.System<PuddleSystem>().TrySpillAt(TestMap!.GridCoords, spilled, out puddleUid, sound: false));
        });
        await RunTicksSync(10);

        var sentBefore = SComp<SlipperyComponent>(puddleUid).LastModifiedTick;
        await Server.WaitPost(() => SEntMan.System<PuddleSystem>().TryAddSolution(puddleUid, new Solution(LubeReagent.Id, FixedPoint2.New(100))));

        // The test map has no air, so the water boils off and the values move until it is gone. The client is
        // always a couple of ticks behind, so only compare once they have stopped
        var solutionSystem = SEntMan.System<SharedSolutionContainerSystem>();
        bool HasWater() => solutionSystem.EnumerateSolutions(puddleUid)
            .Any(solution => solution.Solution.Comp.Solution.ContainsPrototype(WaterReagent.Id));
        for (var i = 0; i < 100 && HasWater(); i++)
        {
            await RunTicksSync(10);
        }

        Assert.That(HasWater(), Is.False, "The water never boiled off.");
        await RunTicksSync(10);
        await RunUntilSynced();

        var server = SComp<SlipperyComponent>(puddleUid).SlipData;
        var client = CComp<SlipperyComponent>(ToClientUid(puddleUid)).SlipData;
        using var scope = Assert.EnterMultipleScope();
        Assert.That(server.SuperSlippery, Is.True, "The lube changed nothing, so this proves nothing.");
        // The client also works these out from the solution, so equal values alone would not show they were sent
        Assert.That(SComp<SlipperyComponent>(puddleUid).LastModifiedTick, Is.GreaterThan(sentBefore), "The change was never sent.");
        Assert.That(client.SuperSlippery, Is.EqualTo(server.SuperSlippery));
        Assert.That(client.SlipFriction, Is.EqualTo(server.SlipFriction));
        Assert.That(client.RequiredSlipSpeed, Is.EqualTo(server.RequiredSlipSpeed));
    }
}
