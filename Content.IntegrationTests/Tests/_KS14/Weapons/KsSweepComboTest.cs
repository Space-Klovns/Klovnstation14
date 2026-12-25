#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.Weapons.Melee;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     A chainsaw's held wide swing, let go at least 20 degrees round from where it was pressed, sweeps between the two
///         for double damage, and half of it goes through armour that would stop all of it.
/// </summary>
[TestOf(typeof(KsSweepComboSystem))]
public sealed class KsSweepComboTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman"; // combat mode, hands

    private const string Dummy = "KsSweepComboTestDummy";

    // Armour that stops all the slash and blunt the chainsaw deals, so whatever of those lands went through it.
    [TestPrototypes]
    private const string Prototypes = @"
- type: damageModifierSet
  id: KsSweepComboTestImmune
  coefficients:
    Slash: 0
    Blunt: 0

- type: entity
  id: KsSweepComboTestDummy
  components:
  - type: Damageable
    damageModifierSet: KsSweepComboTestImmune
  - type: Injurable
";

    [Test]
    public async Task HeldSwingSweepsForDoubleDamage()
    {
        var weapon = await PlaceInHands("Chainsaw");
        await SetCombatMode(true);

        var east = await Spawn(Dummy, TargetCoords);
        var northCoords = new NetCoordinates(PlayerCoords.NetEntity, PlayerCoords.Position + new Vector2(0f, 1f));
        var north = await Spawn(Dummy, northCoords);
        await RunSeconds(1f); // any attack cooldown

        // A swing that was never held reaches only the east dummy, half of it through the armour.
        await HeavyAttack(weapon, TargetCoords, east);
        var single = TotalDamage(east);
        var damage = SEntMan.System<SharedMeleeWeaponSystem>().GetDamage(SEntMan.GetEntity(weapon), SPlayer);
        var armoured = damage.DamageDict["Slash"] + damage.DamageDict["Blunt"];
        Assert.That(single, Is.EqualTo(damage.GetTotal() - armoured * 0.5f),
            "half the chainsaw's slash and blunt should go through armour that stops all of it");

        // Pressed east and let go north, it sweeps the quarter between, through both.
        await RunSeconds(0.4f);
        await StartSweep(weapon, TargetCoords);
        await HeavyAttack(weapon, northCoords, east, north);
        Assert.Multiple(() =>
        {
            Assert.That(TotalDamage(east), Is.EqualTo(single * 3), "the sweep should hit where it started for double");
            Assert.That(TotalDamage(north), Is.EqualTo(single * 2), "the sweep should hit where it was let go for double");
        });

        // Let go only 10 degrees round from where it was pressed is too narrow to sweep.
        await RunSeconds(0.4f);
        await StartSweep(weapon, TargetCoords);
        var slightlyNorthCoords = new NetCoordinates(PlayerCoords.NetEntity, PlayerCoords.Position + new Vector2(1f, 0.1763f));
        await HeavyAttack(weapon, slightlyNorthCoords, east);
        Assert.That(TotalDamage(east), Is.EqualTo(single * 4), "a swing let go too close to where it started should not sweep");

        // Each swing ends its hold, so the next one, never held, is a plain swing.
        await RunSeconds(0.4f);
        await HeavyAttack(weapon, northCoords, north);
        Assert.That(TotalDamage(north), Is.EqualTo(single * 3), "a swing should not sweep from an earlier hold");
    }

    /// <summary>
    ///     Where the swing was pressed is the client's word, and a position's NaN arrives as sent. Taken, it makes every
    ///         comparison with it false, so any swing sweeps.
    /// </summary>
    [Test]
    public async Task SweepCannotStartNowhere()
    {
        var weapon = await PlaceInHands("Chainsaw");
        await SetCombatMode(true);
        await RunTicks(5);

        var sweepComboComponent = SEntMan.GetComponent<KsSweepComboComponent>(SEntMan.GetEntity(weapon));

        await StartSweep(weapon, new NetCoordinates(PlayerCoords.NetEntity, new Vector2(float.NaN, float.NaN)));
        Assert.That(sweepComboComponent.SweepStart, Is.Null, "a hold pressed at no place should not start a sweep");

        await StartSweep(weapon, TargetCoords);
        Assert.That(sweepComboComponent.SweepStart, Is.Not.Null, "a hold pressed at a real place should start one, or this proves nothing");
    }

    private async Task StartSweep(NetEntity weapon, NetCoordinates aim)
    {
        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new KsSweepStartEvent(weapon, aim)));
        await RunTicks(5);
    }

    private async Task HeavyAttack(NetEntity weapon, NetCoordinates aim, params NetEntity[] hit)
    {
        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new HeavyAttackEvent(weapon, new List<NetEntity>(hit), aim)));
        await RunTicks(5);
    }

    private FixedPoint2 TotalDamage(NetEntity entity)
    {
        return SEntMan.System<DamageableSystem>().GetTotalDamage(SEntMan.GetEntity(entity));
    }
}
