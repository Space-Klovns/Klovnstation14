#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Shared._KS14.Flood.Carrier;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.Buckle.Components;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Systems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Client.Timing;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// The attacks of infectors and carriers do something other than hit, and the attacker's client has to know it: an
/// ordinary hit in its place shows damage that the server never dealt.
/// </summary>
public abstract class KsFloodAttackPredictionTest : KsFloodActionTest
{
    protected EntityUid ServerVictim;

    protected async Task SpawnVictim()
    {
        await Server.WaitPost(() =>
        {
            var position = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
            ServerVictim = SEntMan.SpawnAtPosition("MobHuman", position.Offset(new Vector2(0.4f, 0f)));
            SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
        });
        await RunTicks(Server.Timing.TickRate);
    }

    /// <summary>
    /// Attacks the victim from the client, and returns the damage that the client predicts.
    /// </summary>
    protected async Task<float> AttackVictim()
    {
        var damage = 0f;
        await Client.WaitAssertion(() =>
        {
            var victim = CEntMan.GetEntity(SEntMan.GetNetEntity(ServerVictim));
            // The test map has no air, which hurts the victim too.
            var before = CEntMan.System<DamageableSystem>().GetTotalDamage(victim);
            Assert.That(CEntMan.GetComponent<MeleeWeaponComponent>(CPlayer).NextAttack, Is.LessThanOrEqualTo(Client.Timing.CurTime));
            CEntMan.RaisePredictiveEvent(new LightAttackEvent(CEntMan.GetNetEntity(victim), CEntMan.GetNetEntity(CPlayer),
                CEntMan.GetNetCoordinates(CEntMan.GetComponent<TransformComponent>(victim).Coordinates)));
            Assert.That(CEntMan.GetComponent<MeleeWeaponComponent>(CPlayer).NextAttack, Is.GreaterThan(Client.Timing.CurTime),
                "The client did not predict the attack at all.");
            damage = (float)CEntMan.System<DamageableSystem>().GetTotalDamage(victim) - (float)before;
        });
        await RunTicks(10);
        return damage;
    }
}

[TestOf(typeof(KsSharedFloodInfectorSystem))]
public sealed class KsFloodLatchPredictionTest : KsFloodAttackPredictionTest
{
    protected override string PlayerPrototype => "KsFloodInfector";

    [Test]
    public async Task ClientKnowsWhenAnAttackLatches()
    {
        await SpawnVictim();
        Assert.That(await AttackVictim(), Is.Zero, "The client predicted an ordinary hit in place of the latch.");

        TimeSpan nextBite = default;
        await Server.WaitAssertion(() =>
        {
            var component = SEntMan.GetComponent<KsFloodInfectorComponent>(SPlayer);
            Assert.That(component.Host, Is.EqualTo(ServerVictim));
            nextBite = component.NextBite;
        });
        await Client.WaitAssertion(() =>
        {
            var component = CEntMan.GetComponent<KsFloodInfectorComponent>(CPlayer);
            Assert.That(component.Host, Is.EqualTo(CEntMan.GetEntity(SEntMan.GetNetEntity(ServerVictim))));
            Assert.That(component.NextBite, Is.EqualTo(nextBite));
        });
    }

    /// <summary>
    /// The player is attached at once, stays attached while older states are applied, and hears it once.
    /// </summary>
    [Test]
    public async Task LatchIsPredictedAndHeardOnce()
    {
        await SpawnVictim();
        await SendAttack();
        await AssertAttached(true);

        var statesBeforeTheAnswer = 0;
        var clientTiming = Client.ResolveDependency<IClientGameTiming>();
        var lastState = clientTiming.LastRealTick;
        var heard = new HashSet<(EntityUid, string?)>();
        for (var i = 0; i < 20; i++)
        {
            await RunTicks(1);
            await AssertAttached(true);
            await Client.WaitPost(() => CollectBuckleSounds(heard));

            if (SEntMan.GetComponent<KsFloodInfectorComponent>(SPlayer).Host == null && clientTiming.LastRealTick > lastState)
                statesBeforeTheAnswer++;
            lastState = clientTiming.LastRealTick;
        }

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<KsFloodInfectorComponent>(SPlayer).Host, Is.EqualTo(ServerVictim)));
        Assert.That(statesBeforeTheAnswer, Is.Positive, "No older state was applied, so nothing was predicted again.");
        Assert.That(heard.Select(sound => sound.Item2), Is.EqualTo(new[] { "/Audio/Effects/buckle.ogg" }));
    }

    /// <summary>
    /// A latch that the server refuses is taken back whole.
    /// </summary>
    [Test]
    public async Task RefusedLatchIsUndone()
    {
        await SpawnVictim();
        await SendAttack();
        await AssertAttached(true);
        await Server.WaitPost(() => SEntMan.EnsureComponent<KsFloodHostComponent>(ServerVictim));

        await RunTicks(20);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<KsFloodInfectorComponent>(SPlayer).Host, Is.Null));
        await AssertAttached(false);
        await Client.WaitAssertion(() =>
        {
            var victim = CEntMan.GetEntity(SEntMan.GetNetEntity(ServerVictim));
            Assert.That(CEntMan.HasComponent<StrapComponent>(victim), Is.False);
        });
    }

    private async Task SendAttack()
    {
        await Client.WaitPost(() =>
        {
            var victim = CEntMan.GetEntity(SEntMan.GetNetEntity(ServerVictim));
            // Something else predicted on the victim makes the client reset it before the infector.
            CEntMan.System<SharedCombatModeSystem>().SetInCombatMode(victim, true);
            CEntMan.RaisePredictiveEvent(new LightAttackEvent(CEntMan.GetNetEntity(victim), CEntMan.GetNetEntity(CPlayer),
                CEntMan.GetNetCoordinates(CEntMan.GetComponent<TransformComponent>(victim).Coordinates)));
        });
    }

    private async Task AssertAttached(bool attached)
    {
        await Client.WaitAssertion(() =>
        {
            var victim = CEntMan.GetEntity(SEntMan.GetNetEntity(ServerVictim));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(CEntMan.GetComponent<KsFloodInfectorComponent>(CPlayer).Host == victim, Is.EqualTo(attached),
                    "The client has the wrong host.");
                Assert.That(CEntMan.GetComponent<BuckleComponent>(CPlayer).BuckledTo == victim, Is.EqualTo(attached),
                    "The client has the wrong buckle.");
                Assert.That(CEntMan.GetComponent<TransformComponent>(CPlayer).ParentUid == victim, Is.EqualTo(attached),
                    "The client has the infector in the wrong place.");
            }
        });
    }

    /// <summary>
    /// Adds the buckling and unbuckling sounds that the player can hear now.
    /// </summary>
    private void CollectBuckleSounds(HashSet<(EntityUid, string?)> heard)
    {
        var query = CEntMan.AllEntityQueryEnumerator<AudioComponent>();
        while (query.MoveNext(out var uid, out var audioComponent))
        {
            var fileName = audioComponent.FileName;
            if (fileName.Contains("buckle"))
                heard.Add((uid, fileName));
        }
    }
}

[TestOf(typeof(KsSharedFloodCarrierSystem))]
public sealed class KsFloodRupturePredictionTest : KsFloodAttackPredictionTest
{
    protected override string PlayerPrototype => "KsFloodCarrier";

    [Test]
    public async Task ClientKnowsThatAnAttackRuptures()
    {
        await SpawnVictim();
        Assert.That(await AttackVictim(), Is.Zero, "The client predicted an ordinary hit in place of the rupture.");
        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(SPlayer), Is.False));
    }
}
