using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Flood.Npc;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsFloodWeaponSystem))]
public sealed class KsFloodWeaponTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId Combat = "KsFloodCombat";

    [Test]
    public async Task FloodPrioritizesGunsThenGrenadesOverMelee()
    {
        var map = await Pair.CreateTestMap();
        var flood = SEntMan.System<KsFloodWeaponSystem>();
        await Server.WaitAssertion(() =>
        {
            var mob = SSpawnAtPosition(Combat, map.GridCoords);
            var gun = SSpawnAtPosition("WeaponPistolMk58", map.GridCoords);
            var grenade = SSpawnAtPosition("GrenadeFlashBang", map.GridCoords);
            var axe = SSpawnAtPosition("FireAxe", map.GridCoords);
            Assert.That(flood.WeaponUpgradeScore(mob, gun), Is.GreaterThan(flood.WeaponUpgradeScore(mob, grenade)));
            Assert.That(flood.WeaponUpgradeScore(mob, grenade), Is.GreaterThan(flood.WeaponUpgradeScore(mob, axe)));
            Assert.That(flood.WeaponUpgradeScore(mob, axe), Is.GreaterThan(0));
            Assert.That(flood.TryPickupUpgrade(mob, axe), Is.True);
            Assert.That(flood.TryPickupUpgrade(mob, grenade), Is.True);
            Assert.That(flood.TryPickupUpgrade(mob, gun), Is.True);
            Assert.That(SEntMan.System<SharedHandsSystem>().GetActiveItem(mob), Is.EqualTo(gun));
            Assert.That(flood.HeldWeaponRank(mob), Is.EqualTo(KsFloodWeaponRank.Gun));
            Assert.That(SEntMan.HasComponent<Content.Shared.Prying.Components.PryingComponent>(mob), Is.True);
        });
    }

    [TestCase("KsFloodArmed")]
    [TestCase("KsFloodRocket")]
    public async Task AdminFormStartsHoldingItsWeapon(string prototype)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mob = SSpawnAtPosition(prototype, map.GridCoords);
            var held = SEntMan.System<SharedHandsSystem>().GetActiveItem(mob);
            Assert.That(held, Is.Not.Null);
            SEntMan.DeleteEntity(mob);
            Assert.That(SEntMan.EntityExists(held!.Value), Is.False);
        });
    }

    [Test]
    public async Task CombatIgnoresWeakToolsAndSelectsFireAxe()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var combat = SSpawnAtPosition(Combat, center);
            var board = SComp<HTNComponent>(combat).Blackboard;
            var utility = SEntMan.System<NPCUtilitySystem>();
            SSpawnAtPosition("Crowbar", center);
            Assert.That(utility.GetEntities(board, "NearbyMeleeWeapons").Entities, Is.Empty);
            var axe = SSpawnAtPosition("FireAxe", center);
            Assert.That(utility.GetEntities(board, "NearbyMeleeWeapons").GetHighest(), Is.EqualTo(axe));
        });
    }
}
