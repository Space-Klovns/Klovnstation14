#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Weapons.Melee;
using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// The Flood cannot hurt its own in melee, on either side, while the crew fare as they did.
/// </summary>
public abstract class KsFloodFriendlyFireActionTest : KsFloodActionTest
{
    private static readonly EntProtoId Ally = "KsFloodConstructor";
    private static readonly EntProtoId Human = "MobHuman";

    protected EntityUid ServerAlly;
    protected EntityUid ServerCrew;

    protected async Task SpawnBoth()
    {
        await Server.WaitPost(() =>
        {
            var position = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
            ServerAlly = SEntMan.SpawnAtPosition(Ally, position.Offset(new Vector2(0.4f, 0.2f)));
            ServerCrew = SEntMan.SpawnAtPosition(Human, position.Offset(new Vector2(0.4f, -0.2f)));
            SEntMan.System<NPCSystem>().SleepNPC(ServerAlly);
            SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
        });
        await RunTicks(Server.Timing.TickRate);
    }

    protected async Task WideSwing(params EntityUid[] serverTargets)
    {
        await Client.WaitAssertion(() =>
        {
            var targets = new List<NetEntity>();
            foreach (var targetUid in serverTargets)
                targets.Add(SEntMan.GetNetEntity(targetUid));

            Assert.That(CEntMan.GetComponent<MeleeWeaponComponent>(CPlayer).NextAttack, Is.LessThanOrEqualTo(Client.Timing.CurTime));
            var coordinates = CEntMan.GetComponent<TransformComponent>(CEntMan.GetEntity(targets[0])).Coordinates;
            CEntMan.RaisePredictiveEvent(new HeavyAttackEvent(CEntMan.GetNetEntity(CPlayer), targets,
                CEntMan.GetNetCoordinates(coordinates)));
            Assert.That(CEntMan.GetComponent<MeleeWeaponComponent>(CPlayer).NextAttack, Is.GreaterThan(Client.Timing.CurTime),
                "The client did not predict the attack at all.");
        });
        await RunTicks(15);
    }

    // More than the airless test map deals in blunt damage meanwhile, and less than a swing.
    protected const float SwingDamage = 5f;

    // Blunt only, as the airless test map hurts in other ways.
    protected static float Blunt(IEntityManager entities, EntityUid uid)
    {
        var damage = entities.System<DamageableSystem>().GetPositiveDamage((uid, entities.GetComponent<DamageableComponent>(uid)));
        return damage.DamageDict.TryGetValue("Blunt", out var blunt) ? (float)blunt : 0f;
    }
}

[TestOf(typeof(KsMeleeImmuneToSystem))]
public sealed class KsFloodFriendlyFireTest : KsFloodFriendlyFireActionTest
{
    protected override string PlayerPrototype => "KsTestFloodCombat";

    [Test]
    public async Task WideSwingSparesKinAndHitsCrew()
    {
        await SpawnBoth();
        var before = Blunt(SEntMan, ServerCrew);
        await WideSwing(ServerAlly, ServerCrew);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Blunt(SEntMan, ServerAlly), Is.Zero, "A wide swing hurt an ally.");
            Assert.That(Blunt(SEntMan, ServerCrew) - before, Is.GreaterThan(SwingDamage), "A wide swing that caught an ally missed the crew.");
        });
        await Client.WaitAssertion(() =>
            Assert.That(Blunt(CEntMan, CEntMan.GetEntity(SEntMan.GetNetEntity(ServerAlly))), Is.Zero));
    }

    /// <remarks>
    /// The server cannot rely on the client to leave out what the swing passes over.
    /// </remarks>
    [Test]
    public async Task KinSentByAClientDoNotCrowdOthersOut()
    {
        await SpawnBoth();
        var targets = new EntityUid[SharedMeleeWeaponSystem.MaxTargets + 1];
        System.Array.Fill(targets, ServerAlly);
        targets[^1] = ServerCrew;
        var before = Blunt(SEntMan, ServerCrew);
        await WideSwing(targets);

        await Server.WaitAssertion(() =>
            Assert.That(Blunt(SEntMan, ServerCrew) - before, Is.GreaterThan(SwingDamage), "Kin took up all that the swing could hit."));
    }

    [Test]
    public async Task LightAttackAndShoveAreRefused()
    {
        await SpawnBoth();
        await Client.WaitAssertion(() =>
        {
            var allyUid = CEntMan.GetEntity(SEntMan.GetNetEntity(ServerAlly));
            var crewUid = CEntMan.GetEntity(SEntMan.GetNetEntity(ServerCrew));
            var blockerSystem = CEntMan.System<ActionBlockerSystem>();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(blockerSystem.CanAttack(CPlayer, allyUid), Is.False, "The client would predict a hit on an ally.");
                Assert.That(blockerSystem.CanAttack(CPlayer, allyUid, disarm: true), Is.False, "The client would predict a shove.");
                Assert.That(blockerSystem.CanAttack(CPlayer, crewUid), Is.True);
            }
        });

        await Server.WaitAssertion(() =>
        {
            var blockerSystem = SEntMan.System<ActionBlockerSystem>();
            var weaponComponent = SEntMan.GetComponent<MeleeWeaponComponent>(SPlayer);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(SEntMan.System<SharedMeleeWeaponSystem>().AttemptLightAttack(SPlayer, SPlayer, weaponComponent, ServerAlly), Is.False);
                Assert.That(blockerSystem.CanAttack(SPlayer, ServerAlly, disarm: true), Is.False);
                // The crew can still strike the Flood, and each other.
                Assert.That(blockerSystem.CanAttack(ServerCrew, ServerAlly), Is.True);
                Assert.That(blockerSystem.CanAttack(ServerCrew, SPlayer, disarm: true), Is.True);
            }

            // A dead body is spared too, or a swing would destroy what an infector could raise.
            SEntMan.System<MobStateSystem>().ChangeMobState(ServerAlly, MobState.Dead);
            Assert.That(blockerSystem.CanAttack(SPlayer, ServerAlly), Is.False);
            Assert.That(blockerSystem.CanAttack(ServerCrew, ServerAlly), Is.True);
        });
    }

    /// <summary>
    /// A creature without the marker could be hurt by its own.
    /// </summary>
    [Test]
    public async Task EveryFormIsKin()
    {
        await Server.WaitAssertion(() =>
        {
            var factory = SEntMan.ComponentFactory;
            foreach (var prototype in ProtoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (!prototype.TryGetComponent<KsFloodFormComponent>(out _, factory))
                    continue;

                Assert.That(prototype.TryGetComponent<KsFloodKinComponent>(out _, factory), Is.True, prototype.ID);
                Assert.That(prototype.TryGetComponent<KsMeleeImmuneToComponent>(out _, factory), Is.True, prototype.ID);
            }
        });
    }
}

/// <summary>
/// A carrier ruptures on whatever it hits, so what it cannot hit must not reach its on-hit effect.
/// </summary>
[TestOf(typeof(KsMeleeImmuneToSystem))]
public sealed class KsFloodCarrierFriendlyFireTest : KsFloodFriendlyFireActionTest
{
    protected override string PlayerPrototype => "KsTestFloodCarrier";

    [Test]
    public async Task SwingAtKinDoesNotRupture()
    {
        await SpawnBoth();
        await WideSwing(ServerAlly);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.EntityExists(SPlayer), Is.True, "The carrier ruptured on an ally."));
    }
}
