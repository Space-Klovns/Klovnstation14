#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Weapons.Melee;
using Content.Shared.ActionBlocker;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
/// Only the attackers on its list are kept from hitting something with <see cref="KsMeleeImmuneToComponent"/>.
/// </summary>
[TestFixture]
[TestOf(typeof(KsMeleeImmuneToSystem))]
public sealed class KsMeleeImmuneToTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    [TestPrototypes]
    private const string Prototypes = @"
- type: Tag
  id: KsTestMeleeListed

- type: entity
  id: KsTestMeleeListedAttacker
  components:
  - type: CombatMode
  - type: Tag
    tags:
    - KsTestMeleeListed

- type: entity
  id: KsTestMeleeOtherAttacker
  components:
  - type: CombatMode

- type: entity
  id: KsTestMeleeImmune
  components:
  - type: KsMeleeImmuneTo
    attackers:
      tags:
      - KsTestMeleeListed
";

    [Test]
    [TestCase("KsTestMeleeListedAttacker", "KsTestMeleeImmune", false)]
    [TestCase("KsTestMeleeOtherAttacker", "KsTestMeleeImmune", true)]
    [TestCase("KsTestMeleeListedAttacker", "KsTestMeleeOtherAttacker", true)]
    public async Task OnlyListedAttackersAreRefused(string attacker, string target, bool canHit)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var attackerUid = SEntMan.SpawnEntity(attacker, map.GridCoords);
            var targetUid = SEntMan.SpawnEntity(target, map.GridCoords);
            var blockerSystem = SEntMan.System<ActionBlockerSystem>();
            var ev = new KsCanWideSwingHitEvent(attackerUid);
            SEntMan.EventBus.RaiseLocalEvent(targetUid, ref ev);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(!ev.Cancelled, Is.EqualTo(canHit), "Wide swing");
                Assert.That(blockerSystem.CanAttack(attackerUid, targetUid), Is.EqualTo(canHit), "Light attack");
                Assert.That(blockerSystem.CanAttack(attackerUid, targetUid, disarm: true), Is.EqualTo(canHit), "Shove");
            }
        });
    }
}
