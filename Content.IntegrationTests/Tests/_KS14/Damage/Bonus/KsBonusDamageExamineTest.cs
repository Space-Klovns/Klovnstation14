#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.Damage.Bonus;
using Content.Shared._KS14.Examine;
using Content.Shared.CCVar;
using Content.Shared.Damage;
using Content.Shared.Damage.Events;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Damage.Bonus;

/// <summary>
///     Bonus damage is in the Damage verb, with exact numbers, and a weapon's fixed examine lines are where they should be.
/// </summary>
[TestFixture]
[TestOf(typeof(KsBonusDamageSystem))]
[TestOf(typeof(KsExamineTextSystem))]
public sealed class KsBonusDamageExamineTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly EntProtoId _bullet = "KsTestBonusDamageExamineBullet";
    private readonly EntProtoId _weapon = "KsTestBonusDamageExamineWeapon";
    private static readonly ProtoId<DamageTypePrototype> FirstDamageType = "Piercing";
    private static readonly ProtoId<DamageTypePrototype> SecondDamageType = "Heat";

    private const float DamageModifier = 2f;

    // The texts are borrowed from the damage groups: every prototype's locale ids must exist, test ones included.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestBonusDamageExamineWeapon
  description: A test weapon.
  components:
  - type: KsBonusDamage
    bonuses:
    - whitelist:
        components:
        - KsMiningFauna
      damage:
        types:
          Piercing: 7
      targetName: ks-bonus-damage-target-mining-fauna
    - hits: Shot
      damage:
        types:
          Heat: 3
      targetName: damage-group-burn
  - type: KsExamineText
    texts:
    - text: ks-examine-text-bane-mining-fauna
    - text: damage-group-toxin
    - text: damage-group-airloss
    - text: damage-group-genetic
      priority: 10
      requiresDetailsRange: false

- type: entity
  id: KsTestBonusDamageExamineBullet
  components:
  - type: Projectile
    damage:
      types:
        Piercing: 2
  - type: KsBonusDamage
    bonuses:
    - damage:
        types:
          Heat: 3
      targetName: damage-group-burn
    - hits: Melee
      damage:
        types:
          Cold: 4
      targetName: damage-group-metaphysical

- type: entity
  id: KsTestBonusDamageExamineCartridge
  components:
  - type: CartridgeAmmo
    proto: KsTestBonusDamageExamineBullet

- type: entity
  id: KsTestBonusDamageExamineBatteryGun
  components:
  - type: BatteryAmmoProvider
    proto: KsTestBonusDamageExamineBullet
    fireCost: 1
";

    [Test]
    public async Task DamageVerbListsEveryBonusAndDoesNotChangeIt()
    {
        await Server.WaitPost(() =>
            Server.CfgMan.SetCVar(CCVars.PlaytestAllDamageModifier, DamageModifier));

        await Server.WaitAssertion(() =>
        {
            var weaponUid = SEntMan.SpawnEntity(_weapon, MapCoordinates.Nullspace);
            var userUid = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            var bonuses = SEntMan.GetComponent<KsBonusDamageComponent>(weaponUid).Bonuses;
            var original = bonuses.Select(bonus => new DamageSpecifier(bonus.Damage)).ToArray();

            var damageEvent = new DamageExamineEvent(new FormattedMessage(), userUid);
            SEntMan.EventBus.RaiseLocalEvent(weaponUid, ref damageEvent);
            var verbText = damageEvent.Message.ToMarkup();

            // Worked out from the test prototype's own damage, doubled by the modifier above.
            foreach (var (damageType, amount) in new[] { (FirstDamageType, original[0]), (SecondDamageType, original[1]) })
            {
                var expectedLine = Loc.GetString("damage-value",
                    ("type", Server.ProtoMan.Index(damageType).LocalizedName),
                    ("amount", amount.DamageDict[damageType] * DamageModifier));
                Assert.That(verbText, Does.Contain(expectedLine), "The Damage verb must list the modified bonus damage, exactly.");
            }

            Assert.That(verbText, Does.Contain(BonusLine("any", bonuses[0])).And.Contain(BonusLine("shot", bonuses[1])),
                "The Damage verb must say what each bonus is against, and which hits it goes for.");
            Assert.That(BonusLine("any", bonuses[0]), Is.Not.EqualTo(BonusLine("shot", bonuses[0])), "The two lines read the same, so this proves nothing.");

            for (var i = 0; i < original.Length; i++)
                Assert.That(bonuses[i].Damage.Equals(original[i]), "Examining the damage must not change the component's.");
        });
    }

    /// <summary>
    ///     What a round adds is listed where its damage is: with its cartridge, or the battery weapon that fires it. Only for
    ///         shots, which is all it is ever used for there.
    /// </summary>
    [TestCase("KsTestBonusDamageExamineCartridge")]
    [TestCase("KsTestBonusDamageExamineBatteryGun")]
    public async Task DamageVerbListsTheBonusOfTheRound(string prototype)
    {
        await Server.WaitAssertion(() =>
        {
            var uid = SEntMan.SpawnEntity(prototype, MapCoordinates.Nullspace);
            var userUid = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            Assert.That(Server.ProtoMan.Index(_bullet).TryGetComponent<KsBonusDamageComponent>(out var bonusDamageComponent, SEntMan.ComponentFactory));

            var damageEvent = new DamageExamineEvent(new FormattedMessage(), userUid);
            SEntMan.EventBus.RaiseLocalEvent(uid, ref damageEvent);
            var verbText = damageEvent.Message.ToMarkup();

            Assert.That(verbText, Does.Contain(BonusLine("shot", bonusDamageComponent!.Bonuses[0])));
            Assert.That(verbText, Does.Not.Contain(Loc.GetString(bonusDamageComponent.Bonuses[1].TargetName)));
        });
    }

    private string BonusLine(string hits, KsBonusDamage bonus)
    {
        return FormattedMessage.FromMarkupOrThrow(Loc.GetString("ks-bonus-damage-examine",
            ("hits", hits),
            ("target", Loc.GetString(bonus.TargetName)))).ToMarkup();
    }

    /// <summary>
    ///     The listed lines come out one each, in their bands, and in the order listed within a band whatever their spelling.
    /// </summary>
    [Test]
    public async Task ExamineLinesSortByPriorityThenAsListed()
    {
        await Server.WaitAssertion(() =>
        {
            var weaponUid = SEntMan.SpawnEntity(_weapon, MapCoordinates.Nullspace);
            var userUid = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);

            var examined = new ExaminedEvent(new FormattedMessage(), weaponUid, userUid, isInDetailsRange: true,
                hasDescription: false);
            using (examined.PushKsGroup("AHint", KsExaminePriority.Hint))
                examined.PushMarkup("hint reference");
            examined.PushMarkup("upstream default reference");

            SEntMan.EventBus.RaiseLocalEvent(weaponUid, examined);
            var text = examined.GetTotalMessage().ToMarkup();
            var order = new[]
            {
                Line("damage-group-genetic"),
                Line("ks-examine-text-bane-mining-fauna"),
                Line("damage-group-toxin"),
                Line("damage-group-airloss"),
                "hint reference",
                "upstream default reference",
            };

            Assert.That(string.CompareOrdinal(order[2], order[3]), Is.Positive, "The two must be listed against their spelling, or sorting by it would pass.");

            foreach (var line in order)
                Assert.That(text.Split('\n').Count(other => other.Contains(line)), Is.EqualTo(1), $"Not exactly one line with '{line}':\n{text}");

            Assert.That(order.Select(line => text.IndexOf(line, System.StringComparison.Ordinal)), Is.Ordered, $"The lines are out of order:\n{text}");
        });
    }

    [Test]
    public async Task ExamineLineIsHiddenOutsideDetailsRangeUnlessItSaysNot()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var near = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            var far = new EntityCoordinates(testMap.Grid, 8f, 0.5f);
            var weaponUid = SEntMan.SpawnEntity(_weapon, near);
            var examine = SEntMan.System<ExamineSystemShared>();

            var nearText = examine.GetExamineText(weaponUid, SEntMan.SpawnEntity(null, near)).ToMarkup();
            var farText = examine.GetExamineText(weaponUid, SEntMan.SpawnEntity(null, far)).ToMarkup();
            var closeUp = Line("ks-examine-text-bane-mining-fauna");
            var fromAfar = Line("damage-group-genetic");

            Assert.That(nearText, Does.Contain("A test weapon."), "The description is part of the examine text.");
            Assert.That(nearText, Does.Contain(closeUp).And.Contain(fromAfar), "Both kinds of line show in details range.");
            Assert.That(farText, Does.Not.Contain(closeUp), "A line for close up must not show from further off.");
            Assert.That(farText, Does.Contain(fromAfar), "A line that doesn't need details range shows from further off.");
        });
    }

    private string Line(LocId id)
    {
        return FormattedMessage.FromMarkupOrThrow(Loc.GetString(id)).ToMarkup();
    }
}
