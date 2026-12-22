using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Server._KS14.Flood.Biomass;
using Content.Server._KS14.Flood.Carrier;
using Content.Server._KS14.Flood.Npc.Abilities;
using Content.Server._KS14.Flood.Swarm;
using Content.Shared._KS14.Flood.Carrier;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared.Actions;
using Content.Shared.Jittering;
using Content.Shared.StepTrigger.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsFloodCarrierSystem))]
public sealed class KsFloodCarrierTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId Infector = "KsFloodInfector";
    private static readonly EntProtoId Growth = "KsFloodGrowth";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Constructor = "KsFloodConstructor";
    private static readonly EntProtoId Carrier = "KsFloodCarrier";
    private static readonly EntProtoId Spores = "KsFloodSporeTrap";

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

    [Test]
    public async Task CarrierCannotReleaseTwiceOrOverfillTheHive()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            for (var i = 0; i < 29; i++)
                SSpawnAtPosition(Infector, center);

            var carrier = SSpawnAtPosition(Carrier, center);
            var release = new KsFloodRuptureActionEvent { Performer = carrier };
            SEntMan.EventBus.RaiseLocalEvent(carrier, release);
            Assert.That(release.Handled, Is.True);
            Assert.That(CountInfectors(), Is.EqualTo(30));

            var repeat = new KsFloodRuptureActionEvent { Performer = carrier };
            SEntMan.EventBus.RaiseLocalEvent(carrier, repeat);
            Assert.That(repeat.Handled, Is.False);
            Assert.That(CountInfectors(), Is.EqualTo(30));
        });
    }

    [Test]
    public async Task SporesWarnBeforeReleasingFourInfectors()
    {
        var map = await Pair.CreateTestMap();
        EntityUid trap = default;
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            trap = SSpawnAtPosition(Spores, center);
            var human = SSpawnAtPosition(Human, center);
            var attempt = new StepTriggerAttemptEvent { Source = trap, Tripper = human };
            SEntMan.EventBus.RaiseLocalEvent(trap, ref attempt);
            Assert.That(attempt.Continue, Is.True);
            var step = new StepTriggeredOnEvent(trap, human);
            SEntMan.EventBus.RaiseLocalEvent(trap, ref step);
            Assert.That(SComp<KsFloodSporeTrapComponent>(trap).BurstAt, Is.Not.Null);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() => Assert.That(CountInfectors(), Is.Zero));
        await Pair.RunTicksSync(Server.Timing.TickRate * 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(trap), Is.False);
            Assert.That(CountInfectors(), Is.EqualTo(4));
        });
    }

    [Test]
    public async Task ASwollenSporeTrapWaitsForRoomInTheHive()
    {
        var map = await Pair.CreateTestMap();
        EntityUid trap = default;
        var fillers = new List<EntityUid>();
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            for (var i = 0; i < 30; i++)
                fillers.Add(SSpawnAtPosition(Infector, center));

            trap = SSpawnAtPosition(Spores, center);
            var step = new StepTriggeredOnEvent(trap, SSpawnAtPosition(Human, center));
            SEntMan.EventBus.RaiseLocalEvent(trap, ref step);
            Assert.That(SEntMan.HasComponent<JitteringComponent>(trap), Is.True, "A swelling trap does not shake");
        });

        await Pair.RunTicksSync(Server.Timing.TickRate * 3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(trap), Is.True);
            foreach (var filler in fillers)
                SEntMan.DeleteEntity(filler);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate * 3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(trap), Is.False, "The trap did not burst once there was room");
            Assert.That(CountInfectors(), Is.EqualTo(4));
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
    public async Task CrowdingInterruptsTheCarrierWarning()
    {
        var map = await Pair.CreateTestMap();
        var growths = SEntMan.System<KsFloodGrowthSystem>();
        var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
        EntityUid nest = default;
        EntityUid last = default;
        await Server.WaitAssertion(() =>
        {
            nest = SSpawnAtPosition(Growth, center);
            var growth = SComp<KsFloodGrowthComponent>(nest);
            Assert.That(growths.GetSecondsLeft((nest, growth)), Is.EqualTo(120));
#pragma warning disable RA0002 // Skip most of the countdown.
            growth.NextSpawn = Server.Timing.CurTime + TimeSpan.FromSeconds(1);
            growth.Warned = true;
#pragma warning restore RA0002
            for (var i = 0; i < 3; i++)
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
            Assert.That(growths.GetSecondsLeft((nest, growth)), Is.InRange(9, 10));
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
            Assert.That(growths.GetSecondsLeft((nest, growth)), Is.InRange(119, 120));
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
