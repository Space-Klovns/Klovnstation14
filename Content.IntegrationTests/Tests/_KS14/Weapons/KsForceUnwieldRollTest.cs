#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Weapons.Melee;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     Whether a hit knocks a weapon out of a two-handed grip is rolled in shared code, so it has to come out the same
///         every time the same hit is run: the client predicts it and the server confirms it.
/// </summary>
[TestOf(typeof(MeleeForceUnwieldWeaponSystem))]
public sealed class KsForceUnwieldRollTest : GameTest
{
    private readonly EntProtoId _holder = "KsTestUnwieldHolder";
    private readonly EntProtoId _weapon = "KsTestUnwieldWeapon";
    private readonly EntProtoId _club = "KsTestUnwieldClub";

    // Enough holders that half-chance rolls are certain to include both outcomes and, rolled unseeded, to disagree.
    private const int Holders = 40;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: MobHuman
  id: KsTestUnwieldHolder
  components:
  - type: MeleeForceUnwieldWeapon
    unwieldDict:
      Blunt: 2

- type: entity
  id: KsTestUnwieldWeapon
  components:
  - type: Item
  - type: Wieldable
    useDelayOnWield: false
    # No second hand: its placeholder item outlives the tick, and re-wielding would trip over it.
    freeHandsRequired: 0

- type: entity
  id: KsTestUnwieldClub
  components:
  - type: Item
  - type: MeleeWeapon
    damage:
      types:
        Blunt: 25
";

    [Test]
    public async Task TheSameHitRollsTheSameWay()
    {
        var map = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var handsSystem = SEntMan.System<SharedHandsSystem>();
            var wieldableSystem = SEntMan.System<SharedWieldableSystem>();
            var clubUid = SEntMan.SpawnEntity(_club, map.GridCoords);
            var outcomes = new List<bool>();

            for (var i = 0; i < Holders; i++)
            {
                var holderUid = SEntMan.SpawnEntity(_holder, map.GridCoords);
                var weaponUid = SEntMan.SpawnEntity(_weapon, map.GridCoords);
                Assert.That(handsSystem.TryPickupAnyHand(holderUid, weaponUid), Is.True, "precondition: picked up");

                var first = HitUnwields(holderUid, weaponUid);
                var second = HitUnwields(holderUid, weaponUid);

                Assert.That(second, Is.EqualTo(first), "the same hit on the same tick rolled differently");
                outcomes.Add(first);
            }

            Assert.That(outcomes.Distinct().Count(), Is.EqualTo(2), "precondition: the hit is a chance, not a certainty");

            bool HitUnwields(EntityUid holderUid, EntityUid weaponUid)
            {
                wieldableSystem.TryWield(weaponUid, holderUid);
                Assert.That(SEntMan.GetComponent<WieldableComponent>(weaponUid).Wielded, Is.True, "precondition: wielded");
                SEntMan.EventBus.RaiseLocalEvent(holderUid, new AttackedEvent(clubUid, clubUid, map.GridCoords));
                var wieldableComponent = SEntMan.GetComponent<WieldableComponent>(weaponUid);
                var unwielded = !wieldableComponent.Wielded;
                wieldableSystem.TryUnwield(weaponUid, holderUid, force: true);
                return unwielded;
            }
        });
    }
}
