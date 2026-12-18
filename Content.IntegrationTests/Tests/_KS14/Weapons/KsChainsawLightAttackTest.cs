#nullable enable
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     A chainsaw's plain left-click attack hurts what it is aimed at, held in hand or attached as an arm.
/// </summary>
[TestOf(typeof(SharedMeleeWeaponSystem))]
public sealed class KsChainsawLightAttackTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private const string Dummy = "MobHuman";

    [Test]
    public async Task FistLightAttackDamages()
    {
        await SetCombatMode(true);
        await LightAttacksDamage(Player);
    }

    [TestCase("Chainsaw")]
    [TestCase("CombatKnife")] // a weapon with no KS14 melee behaviour, to show the attack itself reaches
    public async Task HeldLightAttackDamages(string prototype)
    {
        var weapon = await PlaceInHands(prototype);
        await SetCombatMode(true);
        await LightAttacksDamage(weapon);
    }

    /// <summary>
    ///     Held down, a chainsaw is held out and hits the first thing along it (KsHoldOutMelee): the client picks the
    ///         target as it does for each attack while use is held.
    /// </summary>
    [Test]
    public async Task HeldOutChainsawDamagesWhatItPointsAt()
    {
        var weapon = await PlaceInHands("Chainsaw");
        await SetCombatMode(true);

        var dummy = await SpawnTarget(Dummy);
        // A wall just past it, within the ray: the ray's hits come back in no particular order.
        var wallCoords = new NetCoordinates(TargetCoords.NetEntity, TargetCoords.Position + new System.Numerics.Vector2(1f, 0f));
        await Spawn("WallSolid", wallCoords);
        await RunSeconds(1f);
        var before = TotalDamage(dummy);

        await Client.WaitPost(() =>
        {
            var melee = CEntMan.System<Content.Client.Weapons.Melee.MeleeWeaponSystem>();
            var aim = CEntMan.System<SharedTransformSystem>().GetMapCoordinates(CEntMan.GetEntity(dummy));
            var picked = melee.KsPickHoldOutTarget(CPlayer, aim, CEntMan.GetComponent<MeleeWeaponComponent>(CEntMan.GetEntity(weapon)).Range);
            Assert.That(picked, Is.EqualTo(CEntMan.GetEntity(dummy)), "the held-out chainsaw should point at the dummy it is aimed at");
            CEntMan.RaisePredictiveEvent(new LightAttackEvent(CEntMan.GetNetEntity(picked), weapon, TargetCoords));
        });
        await RunTicks(5);

        Assert.That(TotalDamage(dummy) - before, Is.GreaterThan(FixedPoint2.New(1)), "the held-out chainsaw should hurt what it points at");
    }

    private async Task LightAttacksDamage(NetEntity weapon)
    {
        var dummy = await SpawnTarget(Dummy);
        await RunSeconds(1f); // any attack cooldown
        var before = TotalDamage(dummy);

        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new LightAttackEvent(dummy, weapon, TargetCoords)));
        await RunTicks(5);

        Assert.That(TotalDamage(dummy) - before, Is.GreaterThan(FixedPoint2.New(1)), "a left click should hurt what it hits");
    }

    private FixedPoint2 TotalDamage(NetEntity entity)
    {
        return SEntMan.System<DamageableSystem>().GetTotalDamage(SEntMan.GetEntity(entity));
    }
}

/// <summary>
///     The same left click from a chainsaw attached as the right arm, which its right hand attacks with.
/// </summary>
[TestOf(typeof(SharedMeleeWeaponSystem))]
public sealed class KsChainsawArmLightAttackTest : InteractionTest
{
    protected override string PlayerPrototype => "KsMobHumanChainsaw";

    [Test]
    public async Task ChainsawArmLightAttackDamages()
    {
        await Server.WaitPost(() => HandSys.SetActiveHand(SPlayer, "right"));
        await SetCombatMode(true);

        var dummy = await SpawnTarget("MobHuman");
        await RunSeconds(1f);

        var weapon = NetEntity.Invalid;
        await Client.WaitPost(() =>
        {
            Assert.That(CEntMan.System<SharedMeleeWeaponSystem>().TryGetWeapon(CPlayer, out var weaponUid, out _), Is.True);
            Assert.That(CEntMan.GetComponent<MetaDataComponent>(weaponUid).EntityPrototype?.ID, Is.EqualTo("Chainsaw"),
                "the client should attack with the chainsaw arm");
            weapon = CEntMan.GetNetEntity(weaponUid);
        });

        var damageable = SEntMan.System<DamageableSystem>();
        var before = damageable.GetTotalDamage(SEntMan.GetEntity(dummy));
        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new LightAttackEvent(dummy, weapon, TargetCoords)));
        await RunTicks(5);

        Assert.That(damageable.GetTotalDamage(SEntMan.GetEntity(dummy)) - before, Is.GreaterThan(FixedPoint2.New(1)),
            "a left click with the chainsaw arm should hurt what it hits");
    }

    /// <summary>
    ///     Holding the button down, as the client's melee update does each tick: a stop while it is attacking (the
    ///         chainsaw attacks automatically), and the next attack once the last one's cooldown is over.
    /// </summary>
    [Test]
    public async Task ChainsawArmHeldDownKeepsDamaging()
    {
        await Server.WaitPost(() => HandSys.SetActiveHand(SPlayer, "right"));
        await SetCombatMode(true);

        var dummy = await SpawnTarget("MobHuman");
        await RunSeconds(1f);

        var damageable = SEntMan.System<DamageableSystem>();
        var before = damageable.GetTotalDamage(SEntMan.GetEntity(dummy));
        var attacks = 0;

        for (var tick = 0; tick < 60; tick++)
        {
            await Client.WaitPost(() =>
            {
                var melee = CEntMan.System<SharedMeleeWeaponSystem>();
                Assert.That(melee.TryGetWeapon(CPlayer, out var weaponUid, out var weapon), Is.True);
                var weaponNet = CEntMan.GetNetEntity(weaponUid);
                var timing = Client.ResolveDependency<Robust.Shared.Timing.IGameTiming>();

                if (weapon!.Attacking)
                    CEntMan.RaisePredictiveEvent(new StopAttackEvent(weaponNet));

                if (weapon.Attacking || weapon.NextAttack > timing.CurTime)
                    return;

                attacks++;
                CEntMan.RaisePredictiveEvent(new LightAttackEvent(dummy, weaponNet, TargetCoords));
            });
            await RunTicks(1);
        }

        await RunTicks(5);
        Assert.That(attacks, Is.GreaterThan(2), "holding the button should keep attacking");
        Assert.That(damageable.GetTotalDamage(SEntMan.GetEntity(dummy)) - before, Is.GreaterThan(FixedPoint2.New(attacks)),
            $"each of the {attacks} attacks should hurt the target");
    }
}
