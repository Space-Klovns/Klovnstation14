#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Power;
using Content.Server._KS14.Power.Bus;
using NUnit.Framework;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Power;

/// <summary>
///     Bus channels on a hand-built strip: three plants (channels 0, 1 and 2, each its own cable) and a light on each
///         channel. A plant switched off darkens its channel's loads only; a load that joins later, or is joined again,
///         follows the channel a <see cref="KsPowerBusGetLoadChannelEvent"/> handler gives it; a channel with no
///         plant is dead while the others are live; channel 0 is the bus as it always was.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPowerBusSystem))]
public sealed class KsPowerBusChannelTest : GameTest
{
    private readonly EntProtoId _generator = "KsTestBusChannelGenerator";
    private readonly EntProtoId _injectorOne = "KsTestBusChannelInjectorOne";
    private readonly EntProtoId _injectorTwo = "KsTestBusChannelInjectorTwo";
    private readonly EntProtoId _injectorPlain = "KsTestBusChannelInjectorPlain";
    private readonly EntProtoId _lightOne = "KsTestBusChannelLightOne";
    private readonly EntProtoId _lightTwo = "KsTestBusChannelLightTwo";
    private readonly EntProtoId _lightPlain = "KsTestBusChannelLightPlain";

    private static readonly EntProtoId CablePrototype = "CableApcExtension";

    private const int SettleTicks = 10;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestBusChannelGenerator
  components:
  - type: Transform
    anchored: true
  - type: NodeContainer
    nodes:
      output:
        !type:CableDeviceNode
        nodeGroupID: Apc
  - type: PowerSupplier
    voltage: Apc
    supplyRate: 10000
    supplyRampRate: 10000
    supplyRampTolerance: 10000
  - type: KsPowerSwitch

- type: entity
  id: KsTestBusChannelInjectorPlain
  components:
  - type: Transform
    anchored: true
  - type: ApcPowerReceiver
    powerLoad: 500
  - type: ExtensionCableReceiver
    receptionRange: 0
  - type: KsPowerBusSource

- type: entity
  parent: KsTestBusChannelInjectorPlain
  id: KsTestBusChannelInjectorOne
  components:
  - type: KsPowerBusSource
    channel: 1

- type: entity
  parent: KsTestBusChannelInjectorPlain
  id: KsTestBusChannelInjectorTwo
  components:
  - type: KsPowerBusSource
    channel: 2

- type: entity
  id: KsTestBusChannelLightPlain
  components:
  - type: Transform
    anchored: true
  - type: PointLight
    enabled: false
  - type: ApcPowerReceiver
  - type: LitOnPowered
  - type: KsPowerBusLoad

- type: entity
  parent: KsTestBusChannelLightPlain
  id: KsTestBusChannelLightOne
  components:
  - type: KsPowerBusLoad
    channel: 1

- type: entity
  parent: KsTestBusChannelLightPlain
  id: KsTestBusChannelLightTwo
  components:
  - type: KsPowerBusLoad
    channel: 2
";

    // A plant is a generator and its injector on a cable of their own; a gap tile keeps the plants apart.
    private static readonly Vector2i PlainPlantTile = new(0, 0);
    private static readonly Vector2i PlantOneTile = new(3, 0);
    private static readonly Vector2i PlantTwoTile = new(6, 0);
    private static readonly Vector2i LightTile = new(9, 0);

    private sealed class Rig
    {
        public Entity<MapGridComponent> Grid;
        public EntityUid MapUid;
        public EntityUid PlainGenerator;
        public EntityUid GeneratorOne;
        public EntityUid GeneratorTwo;
        public EntityUid LightPlain;
        public EntityUid LightOne;
        public EntityUid LightTwo;
    }

    private KsPowerBusChannelProbeSystem Probe => SEntMan.System<KsPowerBusChannelProbeSystem>();

    private EntityCoordinates At(Rig rig, Vector2i tile)
    {
        return SEntMan.System<SharedMapSystem>().GridTileToLocal(rig.Grid.Owner, rig.Grid.Comp, tile);
    }

    private async Task<Rig> BuildRig(bool plantTwo = true)
    {
        var testMap = await Pair.CreateTestMap();
        var rig = new Rig { Grid = testMap.Grid, MapUid = testMap.MapUid };

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x <= LightTile.X + 3; x++)
                mapSystem.SetTile(testMap.Grid, new Vector2i(x, 0), testMap.Tile.Tile);

            EntityUid Plant(Vector2i tile, EntProtoId injector)
            {
                for (var x = 0; x < 2; x++)
                    SEntMan.SpawnAtPosition(CablePrototype, At(rig, tile + new Vector2i(x, 0)));

                var generator = SEntMan.SpawnAtPosition(_generator, At(rig, tile));
                SEntMan.SpawnAtPosition(injector, At(rig, tile + new Vector2i(1, 0)));
                return generator;
            }

            rig.PlainGenerator = Plant(PlainPlantTile, _injectorPlain);
            rig.GeneratorOne = Plant(PlantOneTile, _injectorOne);
            if (plantTwo)
                rig.GeneratorTwo = Plant(PlantTwoTile, _injectorTwo);

            rig.LightPlain = SEntMan.SpawnAtPosition(_lightPlain, At(rig, LightTile));
            rig.LightOne = SEntMan.SpawnAtPosition(_lightOne, At(rig, LightTile + new Vector2i(1, 0)));
            rig.LightTwo = SEntMan.SpawnAtPosition(_lightTwo, At(rig, LightTile + new Vector2i(2, 0)));
        });

        await Pair.RunTicksSync(SettleTicks);
        return rig;
    }

    private bool Lit(EntityUid light)
    {
        return SComp<PointLightComponent>(light).Enabled;
    }

    private async Task SetOn(EntityUid generator, bool on)
    {
        await Server.WaitPost(() => SEntMan.System<KsPowerSwitchSystem>().SetOn(generator, on));
        await Pair.RunTicksSync(SettleTicks);
    }

    private async Task AssertLit(Rig rig, bool plain, bool one, bool two, string when)
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(Lit(rig.LightPlain), Is.EqualTo(plain), $"channel 0 light {when}");
            Assert.That(Lit(rig.LightOne), Is.EqualTo(one), $"channel 1 light {when}");
            Assert.That(Lit(rig.LightTwo), Is.EqualTo(two), $"channel 2 light {when}");
        });
    }

    [Test]
    public async Task EachChannelFollowsItsOwnSources()
    {
        var rig = await BuildRig();
        await AssertLit(rig, plain: true, one: true, two: true, "while every plant runs");

        // The probe outlives a test: forget what earlier ones changed.
        await Server.WaitPost(() => Probe.Changes.Clear());
        await SetOn(rig.GeneratorOne, false);
        await AssertLit(rig, plain: true, one: false, two: true, "with plant 1 off");
        await Server.WaitAssertion(() =>
        {
            var busSystem = SEntMan.System<KsPowerBusSystem>();
            Assert.That(busSystem.IsLive(rig.MapUid, 1), Is.False);
            Assert.That(busSystem.IsLive(rig.MapUid, 2), Is.True);
            Assert.That(busSystem.IsLive(rig.MapUid), Is.True);
            Assert.That(Probe.Changes, Does.Contain((false, 1)), "the change carries its channel");
            Assert.That(Probe.Changes, Does.Not.Contain((false, 0)).And.Not.Contain((false, 2)), "no other channel changed");
        });

        await SetOn(rig.PlainGenerator, false);
        await AssertLit(rig, plain: false, one: false, two: true, "with plants 0 and 1 off");

        await SetOn(rig.GeneratorOne, true);
        await SetOn(rig.PlainGenerator, true);
        await AssertLit(rig, plain: true, one: true, two: true, "with the plants back on");
    }

    [Test]
    public async Task AChannelWithNoSourceIsDeadWhileOthersAreLive()
    {
        var rig = await BuildRig(plantTwo: false);
        await AssertLit(rig, plain: true, one: true, two: false, "with no plant on channel 2");
    }

    [Test]
    public async Task ALateLoadFollowsTheChannelItIsGiven()
    {
        var rig = await BuildRig();
        await SetOn(rig.GeneratorTwo, false);

        EntityUid answered = default;
        EntityUid unanswered = default;
        await Server.WaitPost(() =>
        {
            // Plain prototype, channel 0 in data: the answer moves it to channel 2, which is dead.
            Probe.NextAnswer = 2;
            answered = SEntMan.SpawnAtPosition(_lightPlain, At(rig, LightTile + new Vector2i(3, 0)));
            unanswered = SEntMan.SpawnAtPosition(_lightPlain, At(rig, LightTile + new Vector2i(3, 0)));
        });

        await Pair.RunTicksSync(SettleTicks);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Lit(answered), Is.False, "the load given channel 2 follows the dead channel");
            Assert.That(Lit(unanswered), Is.True, "a load nothing answers for stays on its own channel");
        });

        await SetOn(rig.GeneratorTwo, true);
        await Server.WaitAssertion(() => Assert.That(Lit(answered), Is.True, "and lights with channel 2"));
    }

    [Test]
    public async Task RejoiningLoadsAsksAgain()
    {
        var rig = await BuildRig();
        await Server.WaitPost(() => Probe.Answers[rig.LightPlain] = 1);
        await SetOn(rig.GeneratorOne, false);
        await AssertLit(rig, plain: true, one: false, two: true, "before the re-join: the load still follows channel 0");

        await Server.WaitPost(() => SEntMan.System<KsPowerBusSystem>().RejoinLoads(rig.MapUid));
        await Pair.RunTicksSync(SettleTicks);
        await AssertLit(rig, plain: false, one: false, two: true, "after the re-join: the load follows channel 1");

        await SetOn(rig.GeneratorOne, true);
        await AssertLit(rig, plain: true, one: true, two: true, "when channel 1 comes back");

        // A load whose answer is withdrawn goes home to its prototype's channel.
        await Server.WaitPost(() =>
        {
            Probe.Answers.Remove(rig.LightPlain);
            SEntMan.System<KsPowerBusSystem>().RejoinLoads(rig.MapUid);
        });
        await SetOn(rig.GeneratorOne, false);
        await AssertLit(rig, plain: true, one: false, two: true, "after the answer was withdrawn and re-joined");
    }

    [Test]
    public async Task ASourceCanBeMovedToAnotherChannelWhileLive()
    {
        var rig = await BuildRig(plantTwo: false);
        await AssertLit(rig, plain: true, one: true, two: false, "before the move");

        // Plant 1's injector goes to channel 2: channel 1 loses its only source, channel 2 gains one.
        await Server.WaitPost(() =>
        {
            var anchored = SEntMan.System<SharedMapSystem>().GetAnchoredEntitiesEnumerator(rig.Grid.Owner, rig.Grid.Comp, PlantOneTile + new Vector2i(1, 0));
            while (anchored.MoveNext(out var uid))
            {
                if (SEntMan.TryGetComponent(uid.Value, out Content.Shared._KS14.Power.Bus.KsPowerBusSourceComponent? source))
                    SEntMan.System<KsPowerBusSystem>().SetChannel((uid.Value, source), 2);
            }
        });

        await Pair.RunTicksSync(SettleTicks);
        await AssertLit(rig, plain: true, one: false, two: true, "after the move");
    }
}
