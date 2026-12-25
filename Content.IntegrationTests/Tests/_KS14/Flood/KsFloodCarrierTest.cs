using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Server._KS14.Flood.Biomass;
using Content.Server._KS14.Flood.Carrier;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Npc.Abilities;
using Content.Server._KS14.Flood.Swarm;
using Content.Shared._KS14.Flood.Carrier;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Biomass;
using Content.Server.Destructible;
using Content.Shared.Actions;
using Content.Shared.Chemistry.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Jittering;
using Content.Shared.StepTrigger.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsFloodCarrierSystem))]
public sealed class KsFloodCarrierTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    // Long enough to see it half swollen, with a cloud that is still there to be counted afterwards.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsFloodSporeTrap
  id: KsTestFloodSporeTrap
  components:
  - type: KsFloodSporeTrap
    swellTime: 1
    infectorPrototype: KsTestFloodInfector
    infectors: 2
  - type: KsFloodSporeRelease
    duration: 30
    spreadAmount: 0

- type: entity
  parent: KsFloodGrowth
  id: KsTestFloodGrowth
  components:
  - type: KsFloodGrowth
    spawnInterval: 100
    warningTime: 10
    maxOffspring: 3
    crowdLimit: 2
    crowdRange: 3
";

    private readonly EntProtoId Infector = "KsTestFloodInfector";
    private readonly EntProtoId Growth = "KsTestFloodGrowth";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Constructor = "KsFloodConstructor";
    private readonly EntProtoId Carrier = "KsTestFloodCarrier";
    private readonly EntProtoId Spores = "KsTestFloodSporeTrap";
    private static readonly EntProtoId SporeCloud = "KsFloodSporeCloud";
    private static readonly ProtoId<DamageTypePrototype> Blunt = "Blunt";

    private int CountInfectors()
    {
        var total = 0;
        var query = SEntMan.EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out var form))
        {
            if (form.Form == KsFloodFormKind.Infector && !SEntMan.IsQueuedForDeletion(uid))
                total += SEntMan.System<KsFloodSwarmSystem>().GetMembers(uid);
        }

        return total;
    }

    private int CountClouds()
    {
        var total = 0;
        var query = SEntMan.EntityQueryEnumerator<SmokeComponent, MetaDataComponent>();
        while (query.MoveNext(out _, out _, out var metaDataComponent))
        {
            if (metaDataComponent.EntityPrototype?.ID == SporeCloud.Id)
                total++;
        }

        return total;
    }

    private void SetPopulationCap(int cap)
    {
#pragma warning disable RA0002 // The hive is made on demand, so no prototype of the test's can set it.
        SEntMan.System<KsFloodHiveSystem>().EnsureHive().Comp.PopulationCap = cap;
#pragma warning restore RA0002
    }

    [Test]
    public async Task CarrierCannotReleaseTwiceOrOverfillTheHive()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            // The carrier holds three, and there is room for one of them.
            const int cap = 4;
            SetPopulationCap(cap);
            for (var i = 0; i < cap - 1; i++)
                SSpawnAtPosition(Infector, center);

            var carrier = SSpawnAtPosition(Carrier, center);
            var release = new KsFloodRuptureActionEvent { Performer = carrier };
            SEntMan.EventBus.RaiseLocalEvent(carrier, release);
            Assert.That(release.Handled, Is.True);
            Assert.That(CountInfectors(), Is.EqualTo(cap));

            var repeat = new KsFloodRuptureActionEvent { Performer = carrier };
            SEntMan.EventBus.RaiseLocalEvent(carrier, repeat);
            Assert.That(repeat.Handled, Is.False);
            Assert.That(CountInfectors(), Is.EqualTo(cap));
        });
    }

    [Test]
    public async Task SporesWarnBeforeReleasingInfectors()
    {
        var map = await Pair.CreateTestMap();
        EntityUid trap = default;
        var swellSeconds = 0f;
        var released = 0;
        await Server.WaitAssertion(() =>
        {
            SetPopulationCap(10);
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            trap = SSpawnAtPosition(Spores, center);
            var trapComponent = SComp<KsFloodSporeTrapComponent>(trap);
            swellSeconds = (float)trapComponent.SwellTime.TotalSeconds;
            released = trapComponent.Infectors;
            var human = SSpawnAtPosition(Human, center);
            var attempt = new StepTriggerAttemptEvent { Source = trap, Tripper = human };
            SEntMan.EventBus.RaiseLocalEvent(trap, ref attempt);
            Assert.That(attempt.Continue, Is.True);
            var step = new StepTriggeredOnEvent(trap, human);
            SEntMan.EventBus.RaiseLocalEvent(trap, ref step);
            Assert.That(SComp<KsFloodSporeTrapComponent>(trap).BurstAt, Is.Not.Null);
        });

        await Pair.RunSeconds(swellSeconds / 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(CountInfectors(), Is.Zero);
            Assert.That(CountClouds(), Is.Zero);
        });
        await Pair.RunSeconds(swellSeconds / 2 + 1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(trap), Is.False);
            Assert.That(CountInfectors(), Is.EqualTo(released));
            Assert.That(CountClouds(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ADestroyedSporeTrapLetsOutOneCloud()
    {
        var map = await Pair.CreateTestMap();
        EntityUid trap = default;
        await Server.WaitAssertion(() =>
        {
            trap = SSpawnAtPosition(Spores, map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            var damage = new DamageSpecifier();
            // Far more than destroys it.
            damage.DamageDict.Add(Blunt, 10000);
            SEntMan.System<DamageableSystem>().TryChangeDamage(trap, damage);
            Assert.That(SEntMan.IsQueuedForDeletion(trap), Is.True, "The trap was not destroyed.");
            SEntMan.System<DestructibleSystem>().DestroyEntity(trap);
            Assert.That(CountClouds(), Is.EqualTo(1));
            Assert.That(CountInfectors(), Is.Zero);
        });
    }

    [Test]
    public async Task ASwollenSporeTrapWaitsForRoomInTheHive()
    {
        var map = await Pair.CreateTestMap();
        EntityUid trap = default;
        var fillers = new List<EntityUid>();
        var swellSeconds = 0f;
        var released = 0;
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            const int cap = 2;
            SetPopulationCap(cap);
            for (var i = 0; i < cap; i++)
                fillers.Add(SSpawnAtPosition(Infector, center));

            trap = SSpawnAtPosition(Spores, center);
            var trapComponent = SComp<KsFloodSporeTrapComponent>(trap);
            swellSeconds = (float)trapComponent.SwellTime.TotalSeconds;
            released = trapComponent.Infectors;
            var step = new StepTriggeredOnEvent(trap, SSpawnAtPosition(Human, center));
            SEntMan.EventBus.RaiseLocalEvent(trap, ref step);
            Assert.That(SEntMan.HasComponent<JitteringComponent>(trap), Is.True, "A swelling trap does not shake");
        });

        await Pair.RunSeconds(swellSeconds + 1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(trap), Is.True);
            foreach (var filler in fillers)
                SEntMan.DeleteEntity(filler);
        });

        await Pair.RunSeconds(swellSeconds + 1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(trap), Is.False, "The trap did not burst once there was room");
            Assert.That(CountInfectors(), Is.EqualTo(released));
        });
    }

    [Test]
    public async Task AHeldNestSaysSoLongBeforeItsWarningAndKeepsItsDeadline()
    {
        var map = await Pair.CreateTestMap();
        EntityUid nest = default;
        var crowd = new List<EntityUid>();
        var deadline = TimeSpan.Zero;
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            SetPopulationCap(10);
            nest = SSpawnAtPosition(Growth, center);
            deadline = SComp<KsFloodGrowthComponent>(nest).NextSpawn;
            for (var i = 0; i < SComp<KsFloodGrowthComponent>(nest).CrowdLimit; i++)
            {
                crowd.Add(SSpawnAtPosition(Constructor, center));
                SEntMan.RemoveComponent<HTNComponent>(crowd[i]);
            }
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
        {
            var growth = SComp<KsFloodGrowthComponent>(nest);
            Assert.That(growth.Hold, Is.EqualTo(KsFloodSpawnHold.Crowded), "The hold was not found early");
            Assert.That(growth.NextSpawn, Is.EqualTo(deadline));
            foreach (var form in crowd)
                SEntMan.DeleteEntity(form);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
        {
            var growth = SComp<KsFloodGrowthComponent>(nest);
            Assert.That(growth.Hold, Is.EqualTo(KsFloodSpawnHold.None));
            Assert.That(growth.Warned, Is.False);
            Assert.That(growth.NextSpawn, Is.EqualTo(deadline));
        });
    }

    [Test]
    public async Task CrowdingInterruptsTheNestWarning()
    {
        var map = await Pair.CreateTestMap();
        var growths = SEntMan.System<KsFloodGrowthSystem>();
        var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
        EntityUid nest = default;
        EntityUid last = default;
        await Server.WaitAssertion(() =>
        {
            SetPopulationCap(10);
            nest = SSpawnAtPosition(Growth, center);
            var growth = SComp<KsFloodGrowthComponent>(nest);
            Assert.That(growths.GetSecondsLeft((nest, growth)), Is.EqualTo((int)growth.SpawnInterval.TotalSeconds));
#pragma warning disable RA0002 // Skip most of the countdown.
            growth.NextSpawn = Server.Timing.CurTime + TimeSpan.FromSeconds(1);
            growth.Warned = true;
#pragma warning restore RA0002
            for (var i = 0; i < growth.CrowdLimit; i++)
            {
                last = SSpawnAtPosition(Constructor, center);
                SEntMan.RemoveComponent<HTNComponent>(last);
            }
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
        {
            var growth = SComp<KsFloodGrowthComponent>(nest);
            Assert.That(growth.Hold, Is.EqualTo(KsFloodSpawnHold.Crowded));
            Assert.That(growth.Warned, Is.False);
            Assert.That(growth.Offspring, Is.Empty);
            SEntMan.DeleteEntity(last);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
        {
            var growth = SComp<KsFloodGrowthComponent>(nest);
            Assert.That(growth.Hold, Is.EqualTo(KsFloodSpawnHold.None));
            Assert.That(growth.Warned, Is.True);
            var warningSeconds = (int)growth.WarningTime.TotalSeconds;
            Assert.That(growths.GetSecondsLeft((nest, growth)), Is.InRange(warningSeconds - 1, warningSeconds));
            Assert.That(growth.Offspring, Is.Empty);

            // Advance just the nest to the end of the replacement warning.
#pragma warning disable RA0002
            growth.NextSpawn = Server.Timing.CurTime;
#pragma warning restore RA0002
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
        {
            var growth = SComp<KsFloodGrowthComponent>(nest);
            Assert.That(growth.Offspring, Has.Count.EqualTo(1));
            Assert.That(SComp<KsFloodFormComponent>(growth.Offspring[0]).Form, Is.EqualTo(KsFloodFormKind.Carrier));
            Assert.That(growth.Warned, Is.False);
            var intervalSeconds = (int)growth.SpawnInterval.TotalSeconds;
            Assert.That(growths.GetSecondsLeft((nest, growth)), Is.InRange(intervalSeconds - 1, intervalSeconds));
        });
    }

    [Test]
    public async Task AiCarrierRupturesAsSoonAsItsTargetIsInReach()
    {
        var map = await Pair.CreateTestMap();
        // Several times, so that it can't be down to when some slower check happened to run.
        for (var i = 0; i < 3; i++)
        {
            EntityUid carrier = default;
            await Server.WaitPost(() =>
            {
                var target = SSpawnAtPosition(Human, map.GridCoords);
                carrier = SSpawnAtPosition(Carrier, map.GridCoords);
                var npc = SEntMan.System<NPCSystem>();
                npc.SleepNPC(carrier);
                npc.SetBlackboard(carrier, SComp<KsFloodAutoRuptureComponent>(carrier).TargetKey, target);
            });

            await Pair.RunTicksSync(2);
            await Server.WaitAssertion(() =>
                Assert.That(SEntMan.EntityExists(carrier) && !SEntMan.IsQueuedForDeletion(carrier), Is.False,
                    "The carrier let its target stand beside it."));
            await Pair.RunTicksSync(3);
        }
    }
}
