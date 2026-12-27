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

    private readonly EntProtoId _weapon = "KsTestBonusDamageExamineWeapon";
    private static readonly ProtoId<DamageTypePrototype> FirstDamageType = "Piercing";
    private static readonly ProtoId<DamageTypePrototype> SecondDamageType = "Heat";

    private const float DamageModifier = 2f;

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
    - damage:
        types:
          Heat: 3
      targetName: ks-test-bonus-damage-second-target
  - type: KsExamineText
    texts:
    - text: ks-examine-text-bane-mining-fauna
    - text: ks-test-examine-text-z-first
    - text: ks-test-examine-text-a-second
    - text: ks-test-examine-text-from-afar
      priority: 10
      requiresDetailsRange: false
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

            foreach (var bonus in bonuses)
                Assert.That(verbText, Does.Contain(Loc.GetString(bonus.TargetName)), "The Damage verb must say what the bonus is against.");

            for (var i = 0; i < original.Length; i++)
                Assert.That(bonuses[i].Damage.Equals(original[i]), "Examining the damage must not change the component's.");
        });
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
                Line("ks-test-examine-text-from-afar"),
                Line("ks-examine-text-bane-mining-fauna"),
                Line("ks-test-examine-text-z-first"),
                Line("ks-test-examine-text-a-second"),
                "hint reference",
                "upstream default reference",
            };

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
            var fromAfar = Line("ks-test-examine-text-from-afar");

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
