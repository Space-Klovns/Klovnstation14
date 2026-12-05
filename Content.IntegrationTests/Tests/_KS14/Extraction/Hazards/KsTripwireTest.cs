#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.NPC.Components;
using Content.Server._KS14.NPC.Systems;
using Content.Server._KS14.Power;
using Content.Shared._KS14.Extraction.Hazards;
using Content.Shared._KS14.LaserSight;
using Content.Shared.Audio;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Standing;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     The tripwire alarm (mechanism tests, on a strip of floor with a test plant and test mobs, lights and posts): a
///         mob that crosses the beam sets off the klaxon, a disturbance and the red of the bus lights near it, and the
///         lights come back when it ends (once, for lights two alarms share); anyone still in the beam as it re-arms, or who
///         stands up in it, sets it off again; the garrison, a crawler, an item and a dark or cut post do nothing; a post that is destroyed still rings. Every duration is read from the prototypes.
/// </summary>
[TestFixture]
[TestOf(typeof(SharedKsTripwireSystem))]
public sealed class KsTripwireTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly EntProtoId _postPrototype = "KsTestTripwire";
    private readonly EntProtoId _shortPostPrototype = "KsTestTripwireShort";
    private readonly EntProtoId _mobPrototype = "KsTestTripwireMob";
    private readonly EntProtoId _garrisonMobPrototype = "KsTestTripwireGarrisonMob";
    private readonly EntProtoId _lightPrototype = "KsTestTripwireLight";
    private readonly EntProtoId _listenerPrototype = "KsTestTripwireListener";
    private readonly EntProtoId _cutterPrototype = "KsTestTripwireCutter";
    private readonly EntProtoId _generatorPrototype = "KsTestBusGenerator";
    private readonly EntProtoId _injectorPrototype = "KsTestBusInjector";

    private static readonly EntProtoId CablePrototype = "CableApcExtension";
    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private static readonly ProtoId<DamageTypePrototype> Blunt = "Blunt";

    /// <summary>
    ///     Ticks for the bus to come up and reach the loads, as in the bus test.
    /// </summary>
    private const int SettleTicks = 10;

    private const float WaitCapSeconds = 30f;

    // The plant at x 0 and 1; the posts at x 5 and 7 on y 2, beams running south down their columns; the walkers go in
    // and out of the beam of the first at y 1; a light by the posts and one beyond the range; a listener far off.
    private static readonly Vector2i GeneratorTile = new(0, 0);
    private static readonly Vector2i InjectorTile = new(1, 0);
    private static readonly Vector2i PostTile = new(5, 2);
    private static readonly Vector2i SecondPostTile = new(7, 2);
    private static readonly Vector2i NearLightTile = new(6, 1);
    private static readonly Vector2i FarLightTile = new(13, 1);
    private static readonly Vector2i ListenerTile = new(12, 0);
    private static readonly Vector2 InBeam = new(5.5f, 1.5f);
    private static readonly Vector2 InSecondBeam = new(7.5f, 1.5f);
    private static readonly Vector2 ClearOfBeams = new(3.5f, 1.5f);

    [TestPrototypes]
    private const string Prototypes = @"
- type: npcFaction
  id: KsTestTripwireGarrison

- type: entity
  id: KsTestTripwireMob
  components:
  - type: MobState
  - type: StandingState
  - type: Physics
    bodyType: Dynamic
    fixedRotation: true
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeCircle
          radius: 0.25
        density: 100
        mask:
        - MobMask
        layer:
        - MobLayer

- type: entity
  parent: KsTestTripwireMob
  id: KsTestTripwireGarrisonMob
  components:
  - type: NpcFactionMember
    factions:
    - KsTestTripwireGarrison

- type: entity
  parent: KsRaidTripwire
  id: KsTestTripwire
  components:
  - type: KsTripwire
    exemptFactions:
    - KsTestTripwireGarrison
    cutDelay: 0.5
    alarmDuration: 2
    lightRange: 5
    alarmEnergyFactor: 2

- type: entity
  parent: KsTestTripwire
  id: KsTestTripwireShort
  components:
  - type: KsTripwire
    alarmDuration: 1

- type: entity
  id: KsTestTripwireLight
  components:
  - type: Transform
    anchored: true
  - type: PointLight
    enabled: false
    color: '#20ff20'
    energy: 2
  - type: ApcPowerReceiver
  - type: LitOnPowered
  - type: KsPowerBusLoad

- type: entity
  id: KsTestTripwireListener
  components:
  - type: NpcSensors

- type: entity
  id: KsTestTripwireCutter
  components:
  - type: Item
  - type: Tool
    qualities:
    - Cutting
";

    private sealed class Rig
    {
        public Entity<MapGridComponent> Grid;
        public EntityUid Generator;
        public EntityUid Post;
        public EntityUid NearLight;
        public EntityUid FarLight;
        public EntityUid Listener;
    }

    private Rig _rig = new();

    private EntityCoordinates At(Vector2i tile)
    {
        return SEntMan.System<SharedMapSystem>().GridTileToLocal(_rig.Grid.Owner, _rig.Grid.Comp, tile);
    }

    private EntityCoordinates At(Vector2 position)
    {
        return new EntityCoordinates(_rig.Grid.Owner, position);
    }

    [SetUp]
    public async Task SetUpRig()
    {
        var testMap = await Pair.CreateTestMap();
        _rig = new Rig { Grid = testMap.Grid };

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x <= FarLightTile.X; x++)
            {
                for (var y = 0; y <= 2; y++)
                {
                    mapSystem.SetTile(testMap.Grid, new Vector2i(x, y), testMap.Tile.Tile);
                }
            }

            SEntMan.SpawnAtPosition(CablePrototype, At(GeneratorTile));
            SEntMan.SpawnAtPosition(CablePrototype, At(InjectorTile));
            _rig.Generator = SEntMan.SpawnAtPosition(_generatorPrototype, At(GeneratorTile));
            SEntMan.SpawnAtPosition(_injectorPrototype, At(InjectorTile));

            _rig.NearLight = SEntMan.SpawnAtPosition(_lightPrototype, At(NearLightTile));
            _rig.FarLight = SEntMan.SpawnAtPosition(_lightPrototype, At(FarLightTile));
            _rig.Listener = SEntMan.SpawnAtPosition(_listenerPrototype, At(ListenerTile));
            _rig.Post = SEntMan.SpawnAtPosition(_postPrototype, At(PostTile));
        });

        await Pair.RunTicksSync(SettleTicks);
    }

    private async Task<EntityUid> SpawnPost(EntProtoId prototype, Vector2i tile)
    {
        var uid = EntityUid.Invalid;
        await Server.WaitPost(() => uid = SEntMan.SpawnAtPosition(prototype, At(tile)));
        return uid;
    }

    private async Task<EntityUid> SpawnAt(EntProtoId prototype, Vector2 position)
    {
        var uid = EntityUid.Invalid;
        await Server.WaitPost(() => uid = SEntMan.SpawnAtPosition(prototype, At(position)));
        await Pair.RunTicksSync(2);
        return uid;
    }

    /// <summary>
    ///     Teleports the mob and wakes it, as walking would: a body that fell asleep standing still keeps its old contacts
    ///         through a teleport, so it would never leave or re-enter the beam (the physics-queries skill).
    /// </summary>
    private async Task MoveTo(EntityUid uid, Vector2 position)
    {
        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedTransformSystem>().SetCoordinates(uid, At(position));
            SEntMan.System<SharedPhysicsSystem>().WakeBody(uid);
        });

        await Pair.RunTicksSync(3);
    }

    private bool IsAlarming(EntityUid post)
    {
        return SEntMan.HasComponent<KsTripwireAlarmingComponent>(post);
    }

    private bool Heard()
    {
        return SComp<NpcSensorsComponent>(_rig.Listener).AggregatedEffects.ContainsKey(NpcSensorSystem.DisturbanceCoordinatesSensorKey);
    }

    private Color ColorOf(EntityUid light)
    {
        return SComp<Robust.Server.GameObjects.PointLightComponent>(light).Color;
    }

    private float EnergyOf(EntityUid light)
    {
        return SComp<Robust.Server.GameObjects.PointLightComponent>(light).Energy;
    }

    private (Color Color, float Energy) Original(EntityUid light)
    {
        return (ColorOf(light), EnergyOf(light));
    }

    private async Task<bool> WaitUntil(Func<bool> condition, float capSeconds = WaitCapSeconds)
    {
        var ticks = (int) Math.Ceiling(capSeconds * Server.CfgMan.GetCVar(Robust.Shared.CVars.NetTickrate));
        for (var tick = 0; tick < ticks; tick++)
        {
            var reached = false;
            await Server.WaitPost(() => reached = condition());
            if (reached)
                return true;

            await Pair.RunTicksSync(1);
        }

        return false;
    }

    [Test]
    public async Task IntruderTrips()
    {
        var (nearColor, nearEnergy) = (Color.Black, 0f);
        var (farColor, farEnergy) = (Color.Black, 0f);
        await Server.WaitPost(() =>
        {
            (nearColor, nearEnergy) = Original(_rig.NearLight);
            (farColor, farEnergy) = Original(_rig.FarLight);
        });

        var mobUid = await SpawnAt(_mobPrototype, ClearOfBeams);
        Assert.That(IsAlarming(_rig.Post), Is.False, "precondition: the post is quiet before anyone crosses");
        await MoveTo(mobUid, InBeam);

        await Server.WaitAssertion(() =>
        {
            var post = new Entity<KsTripwireComponent>(_rig.Post, SComp<KsTripwireComponent>(_rig.Post));
            Assert.Multiple(() =>
            {
                Assert.That(IsAlarming(_rig.Post), Is.True, "crossing the beam should sound the alarm");
                Assert.That(SComp<AmbientSoundComponent>(_rig.Post).Enabled, Is.True, "the klaxon should sound from the post");
                Assert.That(Heard(), Is.True, "the NPCs in range should hear the disturbance");
                Assert.That(ColorOf(_rig.NearLight), Is.EqualTo(post.Comp.AlarmColor), "a bus light near the post should turn red");
                Assert.That(EnergyOf(_rig.NearLight), Is.EqualTo(nearEnergy * post.Comp.AlarmEnergyFactor).Within(0.001f));
                Assert.That(ColorOf(_rig.FarLight), Is.EqualTo(farColor), "a light beyond the range should stay as it was");
                Assert.That(EnergyOf(_rig.FarLight), Is.EqualTo(farEnergy).Within(0.001f));
                Assert.That(ColorOf(_rig.NearLight), Is.Not.EqualTo(nearColor), "precondition: the light was not red already");
            });
        });
    }

    [Test]
    public async Task GarrisonDoesNotTrip()
    {
        var mobUid = await SpawnAt(_garrisonMobPrototype, ClearOfBeams);
        await MoveTo(mobUid, InBeam);
        await RunSeconds(1f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsAlarming(_rig.Post), Is.False, "a mob of an exempt faction should cross freely");
            Assert.That(Heard(), Is.False);
        });
    }

    [Test]
    public async Task CrawlingUnderTheBeamDoesNotTrip()
    {
        var mobUid = await SpawnAt(_mobPrototype, ClearOfBeams);
        await Server.WaitPost(() => SEntMan.System<StandingStateSystem>().Down(mobUid, playSound: false, dropHeldItems: false, force: true));
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() => Assert.That(SEntMan.System<StandingStateSystem>().IsDown(mobUid), Is.True, "precondition: the mob lies down"));

        await MoveTo(mobUid, InBeam);
        await RunSeconds(1f);

        await Server.WaitAssertion(() => Assert.That(IsAlarming(_rig.Post), Is.False, "a mob lying down should pass under the beam"));
    }

    [Test]
    public async Task AlarmEndsAndRearms()
    {
        var (nearColor, nearEnergy) = (Color.Black, 0f);
        await Server.WaitPost(() => (nearColor, nearEnergy) = Original(_rig.NearLight));

        var mobUid = await SpawnAt(_mobPrototype, ClearOfBeams);
        await MoveTo(mobUid, InBeam);
        await Server.WaitAssertion(() => Assert.That(IsAlarming(_rig.Post), Is.True, "precondition: the first crossing set it off"));

        // Out of the beam before it re-arms: someone still in it would set it off again.
        await MoveTo(mobUid, ClearOfBeams);
        Assert.That(await WaitUntil(() => !IsAlarming(_rig.Post)), Is.True, "the alarm should end by itself");
        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(SComp<AmbientSoundComponent>(_rig.Post).Enabled, Is.False, "the klaxon should stop");
                Assert.That(ColorOf(_rig.NearLight), Is.EqualTo(nearColor), "the light should be its colour again");
                Assert.That(EnergyOf(_rig.NearLight), Is.EqualTo(nearEnergy).Within(0.001f), "and its energy");
                Assert.That(SEntMan.HasComponent<KsAlarmLitComponent>(_rig.NearLight), Is.False, "and carry no mark of the alarm");
            });
        });

        // In again.
        await MoveTo(mobUid, InBeam);
        await Server.WaitAssertion(() => Assert.That(IsAlarming(_rig.Post), Is.True, "a second crossing should set it off again"));
    }

    /// <summary>
    ///     Someone who stays in the beam through the alarm sets it off again as it re-arms, though they touched it all
    ///         along, and lie asleep in it by then.
    /// </summary>
    [Test]
    public async Task StillInTheBeamAtRearmTripsAgain()
    {
        var mobUid = await SpawnAt(_mobPrototype, ClearOfBeams);
        await MoveTo(mobUid, InBeam);

        var firstAlarmEnd = TimeSpan.Zero;
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsAlarming(_rig.Post), Is.True, "precondition: the first crossing set it off");
            firstAlarmEnd = SComp<KsTripwireAlarmingComponent>(_rig.Post).AlarmEnd;
        });

        Assert.That(await WaitUntil(() => !SComp<PhysicsComponent>(mobUid).Awake, capSeconds: 1.5f), Is.True,
            "precondition: the mob standing still in the beam falls asleep before the alarm ends");
        Assert.That(await WaitUntil(() => SGameTiming.CurTime > firstAlarmEnd), Is.True, "precondition: the first alarm's time runs out");
        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsAlarming(_rig.Post), Is.True, "someone still in the beam as it re-arms should set it off again");
            Assert.That(SComp<KsTripwireAlarmingComponent>(_rig.Post).AlarmEnd, Is.GreaterThan(firstAlarmEnd),
                "the alarm should start again, not just carry on past its end");
        });

        // Out of the beam, it ends after all.
        await MoveTo(mobUid, ClearOfBeams);
        Assert.That(await WaitUntil(() => !IsAlarming(_rig.Post)), Is.True, "with the beam clear the alarm should end");
    }

    /// <summary>
    ///     A mob that crawls under the beam and stands up in it sets it off: it touched the beam all along.
    /// </summary>
    [Test]
    public async Task StandingUpInTheBeamTrips()
    {
        var mobUid = await SpawnAt(_mobPrototype, ClearOfBeams);
        await Server.WaitPost(() => SEntMan.System<StandingStateSystem>().Down(mobUid, playSound: false, dropHeldItems: false, force: true));
        await Pair.RunTicksSync(2);

        await MoveTo(mobUid, InBeam);
        await RunSeconds(1f);
        await Server.WaitAssertion(() => Assert.That(IsAlarming(_rig.Post), Is.False, "precondition: crawling under the beam does not set it off"));

        await Server.WaitPost(() => Assert.That(SEntMan.System<StandingStateSystem>().Stand(mobUid, force: true), Is.True, "precondition: the mob stands up"));
        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() => Assert.That(IsAlarming(_rig.Post), Is.True, "standing up in the beam should set it off"));
    }

    /// <summary>
    ///     A dark post lit again with someone already standing in its beam goes off.
    /// </summary>
    [Test]
    public async Task PoweredUpWithSomeoneInTheBeamTrips()
    {
        await Server.WaitPost(() => SEntMan.System<KsPowerSwitchSystem>().SetOn(_rig.Generator, false));
        await Pair.RunTicksSync(SettleTicks);

        var mobUid = await SpawnAt(_mobPrototype, ClearOfBeams);
        await MoveTo(mobUid, InBeam);
        await RunSeconds(1f);
        await Server.WaitAssertion(() => Assert.That(IsAlarming(_rig.Post), Is.False, "precondition: the dark post does not trip"));

        await Server.WaitPost(() => SEntMan.System<KsPowerSwitchSystem>().SetOn(_rig.Generator, true));
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsLaserSightComponent>(_rig.Post).Enabled, Is.True, "precondition: the beam is lit again");
            Assert.That(IsAlarming(_rig.Post), Is.True, "a post lit with someone in its beam should set it off");
        });
    }

    [Test]
    public async Task SharedLightIsRestoredOnceByTheLastAlarm()
    {
        var shortPost = await SpawnPost(_shortPostPrototype, SecondPostTile);
        await Pair.RunTicksSync(SettleTicks);

        var (nearColor, nearEnergy) = (Color.Black, 0f);
        await Server.WaitPost(() => (nearColor, nearEnergy) = Original(_rig.NearLight));

        // The first post's alarm is the longer one.
        var firstMobUid = await SpawnAt(_mobPrototype, InBeam);
        await Server.WaitAssertion(() => Assert.That(IsAlarming(_rig.Post), Is.True, "precondition: the first post is set off"));

        var secondMobUid = await SpawnAt(_mobPrototype, InSecondBeam);
        await Server.WaitAssertion(() => Assert.That(IsAlarming(shortPost), Is.True, "precondition: the second post is set off"));

        // Both out of the beams, which would set them off again as they re-arm.
        await MoveTo(firstMobUid, ClearOfBeams);
        await MoveTo(secondMobUid, ClearOfBeams);

        // The short alarm (the second) ends while the first still holds the light.
        Assert.That(await WaitUntil(() => !IsAlarming(shortPost)), Is.True, "the short alarm should end");
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsAlarming(_rig.Post), Is.True, "precondition: the first alarm outlasts the second");
            Assert.That(ColorOf(_rig.NearLight), Is.Not.EqualTo(nearColor), "the light should stay red while another alarm holds it");
        });

        Assert.That(await WaitUntil(() => !IsAlarming(_rig.Post)), Is.True, "the first alarm should end too");
        await Server.WaitAssertion(() =>
        {
            Assert.That(ColorOf(_rig.NearLight), Is.EqualTo(nearColor), "the last alarm to end should give the colour back");
            Assert.That(EnergyOf(_rig.NearLight), Is.EqualTo(nearEnergy).Within(0.001f), "exactly the original energy, not a multiple of it");
        });
    }

    [Test]
    public async Task DarkTripwireIsInert()
    {
        await Server.WaitPost(() => SEntMan.System<KsPowerSwitchSystem>().SetOn(_rig.Generator, false));
        await Pair.RunTicksSync(SettleTicks);
        await Server.WaitAssertion(() => Assert.That(SComp<KsLaserSightComponent>(_rig.Post).Enabled, Is.False, "the beam should go dark with the bus"));

        var mobUid = await SpawnAt(_mobPrototype, ClearOfBeams);
        await MoveTo(mobUid, InBeam);
        await RunSeconds(1f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsAlarming(_rig.Post), Is.False, "a post with no power should not trip");
            Assert.That(Heard(), Is.False);
        });
    }

    /// <summary>
    ///     A post with no power does nothing, whatever sets it off: smashed dark, it does not disturb the NPCs either.
    /// </summary>
    [Test]
    public async Task SmashingADarkTripwireIsSilent()
    {
        await Server.WaitPost(() => SEntMan.System<KsPowerSwitchSystem>().SetOn(_rig.Generator, false));
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitPost(() =>
        {
            var damage = new DamageSpecifier(Server.ProtoMan.Index(Blunt), 100000);
            SEntMan.System<DamageableSystem>().TryChangeDamage(_rig.Post, damage, ignoreResistances: true);
        });

        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(_rig.Post), Is.True, "precondition: the post was destroyed");
            Assert.That(Heard(), Is.False, "a post with no power should not disturb anyone as it is smashed");
        });
    }

    [Test]
    public async Task CuttingIsSilent()
    {
        await Server.WaitAssertion(() => Assert.That(SComp<KsLaserSightComponent>(_rig.Post).Enabled, Is.True, "precondition: the beam is lit"));

        EntityUid userUid = EntityUid.Invalid, cutterUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            userUid = SEntMan.SpawnAtPosition(HumanPrototype, At(new Vector2(4.5f, 2.5f)));
            cutterUid = SEntMan.SpawnAtPosition(_cutterPrototype, At(new Vector2(4.5f, 2.5f)));
        });

        await Pair.RunTicksSync(2);
        await Server.WaitPost(() =>
        {
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickup(userUid, cutterUid), Is.True, "precondition: the user holds the cutters");
            Assert.That(SEntMan.System<SharedInteractionSystem>().InteractUsing(userUid, cutterUid, _rig.Post, At(PostTile)), Is.True, "cutters should start cutting the post");
        });

        Assert.That(await WaitUntil(() => SComp<KsTripwireComponent>(_rig.Post).Cut), Is.True, "the do-after should cut the post");
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsAlarming(_rig.Post), Is.False, "cutting should be silent");
            Assert.That(Heard(), Is.False);
            Assert.That(SComp<KsLaserSightComponent>(_rig.Post).Enabled, Is.False, "a cut post should have its beam off");
        });

        var mobUid = await SpawnAt(_mobPrototype, ClearOfBeams);
        await MoveTo(mobUid, InBeam);
        await RunSeconds(1f);
        await Server.WaitAssertion(() => Assert.That(IsAlarming(_rig.Post), Is.False, "a cut post should not trip"));
    }

    [Test]
    public async Task SmashingTheTripwireRingsOnce()
    {
        await Server.WaitPost(() =>
        {
            var damage = new DamageSpecifier(Server.ProtoMan.Index(Blunt), 100000);
            SEntMan.System<DamageableSystem>().TryChangeDamage(_rig.Post, damage, ignoreResistances: true);
        });

        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(_rig.Post), Is.True, "precondition: the post was destroyed");
            Assert.That(Heard(), Is.True, "a post that is smashed should still be heard");
            Assert.That(SEntMan.HasComponent<KsAlarmLitComponent>(_rig.NearLight), Is.False, "and leave no light red behind it");
        });
    }
}
