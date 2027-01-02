using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Server._KS14.Flood.Npc.Weapons;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsFloodWeaponSystem))]
public sealed class KsFloodWeaponTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    // One weapon well above what the form hits with empty-handed, and one well below.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: FireAxe
  id: KsTestFloodStrongMelee
  components:
  - type: MeleeWeapon
    attackRate: 1
    damage:
      types:
        Slash: 100

- type: entity
  parent: Crowbar
  id: KsTestFloodWeakMelee
  components:
  - type: MeleeWeapon
    attackRate: 1
    damage:
      types:
        Blunt: 1
";

    private readonly EntProtoId Combat = "KsTestFloodCombat";

    private static readonly EntProtoId Pistol = "WeaponPistolMk58";
    private static readonly EntProtoId Flashbang = "GrenadeFlashBang";
    private readonly EntProtoId FireAxe = "KsTestFloodStrongMelee";

    [TestCase(false)]
    [TestCase(true)]
    public async Task FloodPrioritizesGunsThenGrenadesOverMelee(bool grenadeFirst)
    {
        var map = await Pair.CreateTestMap();
        var flood = SEntMan.System<KsFloodWeaponSystem>();
        await Server.WaitAssertion(() =>
        {
            var mob = SSpawnAtPosition(Combat, map.GridCoords);
            var gun = SSpawnAtPosition(Pistol, map.GridCoords);
            var grenade = SSpawnAtPosition(Flashbang, map.GridCoords);
            var axe = SSpawnAtPosition(FireAxe, map.GridCoords);
            Assert.That(flood.WeaponUpgradeScore(mob, gun), Is.GreaterThan(flood.WeaponUpgradeScore(mob, grenade)));
            Assert.That(flood.WeaponUpgradeScore(mob, grenade), Is.GreaterThan(flood.WeaponUpgradeScore(mob, axe)));
            Assert.That(flood.WeaponUpgradeScore(mob, axe), Is.GreaterThan(0));
            var handsSystem = SEntMan.System<SharedHandsSystem>();
            if (grenadeFirst)
            {
                Assert.That(flood.TryPickupUpgrade(mob, grenade), Is.True);
                Assert.That(flood.TryPickupUpgrade(mob, axe), Is.False);
                Assert.That(handsSystem.TryPickupAnyHand(mob, axe), Is.True);
            }
            else
            {
                Assert.That(flood.TryPickupUpgrade(mob, axe), Is.True);
                Assert.That(flood.TryPickupUpgrade(mob, grenade), Is.True);
            }

            Assert.That(flood.TryPickupUpgrade(mob, gun), Is.True);
            Assert.That(handsSystem.GetActiveItem(mob), Is.EqualTo(gun));
            Assert.That(handsSystem.IsHolding(mob, grenade), Is.True);
            Assert.That(handsSystem.IsHolding(mob, axe), Is.False);
            Assert.That(flood.HeldWeaponRank(mob), Is.EqualTo(KsFloodWeaponRank.Gun));
            Assert.That(SEntMan.HasComponent<Content.Shared.Prying.Components.PryingComponent>(mob), Is.True);
        });
    }

    [Test]
    public async Task CombatIgnoresWeakToolsAndSelectsStrongOnes()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var combat = SSpawnAtPosition(Combat, center);
            var board = SComp<HTNComponent>(combat).Blackboard;
            var utility = SEntMan.System<NPCUtilitySystem>();
            SSpawnAtPosition("KsTestFloodWeakMelee", center);
            Assert.That(utility.GetEntities(board, "NearbyMeleeWeapons").Entities, Is.Empty);
            var axe = SSpawnAtPosition(FireAxe, center);
            Assert.That(utility.GetEntities(board, "NearbyMeleeWeapons").GetHighest(), Is.EqualTo(axe));
        });
    }
}
