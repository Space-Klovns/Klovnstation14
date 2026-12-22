#nullable enable
using System.Numerics;
using Content.Shared._KS14.Flood.Carrier;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Systems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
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
