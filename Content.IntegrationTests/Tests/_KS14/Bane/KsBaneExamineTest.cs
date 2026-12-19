#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.Bane;
using Content.Shared._KS14.Examine;
using Content.Shared.CCVar;
using Content.Shared.Damage.Events;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Bane;

/// <summary>
///     A bane's extra damage is in the Damage verb, with exact numbers, and its examine text is one short line.
/// </summary>
[TestFixture]
[TestOf(typeof(KsBaneSystem))]
public sealed class KsBaneExamineTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly EntProtoId _weapon = "KsTestBaneExamineWeapon";
    private readonly ProtoId<DamageTypePrototype> _damageType = "Piercing";

    private const float DamageModifier = 2f;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestBaneExamineWeapon
  description: A test weapon.
  components:
  - type: KsBane
    whitelist:
      components:
      - KsMiningFauna
    damage:
      types:
        Piercing: 7
    targetName: ks-bane-target-mining-fauna
";

    [Test]
    public async Task DamageVerbCarriesTheBaneNumbersAndDoesNotChangeTheBane()
    {
        await Server.WaitPost(() =>
            Server.CfgMan.SetCVar(CCVars.PlaytestAllDamageModifier, DamageModifier));

        await Server.WaitAssertion(() =>
        {
            var weaponUid = SEntMan.SpawnEntity(_weapon, MapCoordinates.Nullspace);
            var userUid = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            var bane = SEntMan.GetComponent<KsBaneComponent>(weaponUid);
            var originalDamage = new Dictionary<ProtoId<DamageTypePrototype>, FixedPoint2>(bane.Damage.DamageDict);

            var damageEvent = new DamageExamineEvent(new FormattedMessage(), userUid);
            SEntMan.EventBus.RaiseLocalEvent(weaponUid, ref damageEvent);
            var verbText = damageEvent.Message.ToMarkup();

            // Independent oracle: the test prototype's own Piercing damage, doubled by the modifier above.
            var expectedDamage = originalDamage[_damageType] * DamageModifier;
            var expectedLine = Loc.GetString("damage-value",
                ("type", Server.ProtoMan.Index(_damageType).LocalizedName),
                ("amount", expectedDamage));
            Assert.That(verbText, Does.Contain(expectedLine),
                "The Damage verb must list the modified bane damage, exactly.");
            Assert.That(verbText, Does.Contain(Loc.GetString(bane.TargetName)),
                "The Damage verb must say what the bane is against.");

            Assert.That(bane.Damage.DamageDict.Count, Is.EqualTo(originalDamage.Count),
                "Examining the damage must not mutate the component's bane damage.");
            foreach (var (damageType, amount) in originalDamage)
            {
                Assert.That(bane.Damage.DamageDict[damageType], Is.EqualTo(amount),
                    "Examining the damage must not mutate the component's bane damage.");
            }
        });
    }

    [Test]
    public async Task ExamineTextHasOneLineNamingTheTarget()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            var weaponUid = SEntMan.SpawnEntity(_weapon, coordinates);
            var userUid = SEntMan.SpawnEntity(null, coordinates);

            var text = SEntMan.System<ExamineSystemShared>().GetExamineText(weaponUid, userUid).ToMarkup();
            var target = Loc.GetString(SEntMan.GetComponent<KsBaneComponent>(weaponUid).TargetName);
            var baneLine = FormattedMessage.FromMarkupOrThrow(Loc.GetString("ks-bane-examine", ("target", target))).ToMarkup();

            Assert.That(text, Does.Contain("A test weapon."), "The description is part of the examine text.");
            var lines = text.Split('\n');
            Assert.That(lines.Count(line => line.Contains(baneLine)), Is.EqualTo(1),
                "The bane note must be a single line.");
        });
    }

    [Test]
    public async Task ExamineLineSortsInThePropertyBand()
    {
        await Server.WaitAssertion(() =>
        {
            var weaponUid = SEntMan.SpawnEntity(_weapon, MapCoordinates.Nullspace);
            var userUid = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            var target = Loc.GetString(SEntMan.GetComponent<KsBaneComponent>(weaponUid).TargetName);
            var baneLine = FormattedMessage.FromMarkupOrThrow(Loc.GetString("ks-bane-examine", ("target", target))).ToMarkup();

            var examined = new ExaminedEvent(new FormattedMessage(), weaponUid, userUid, isInDetailsRange: true,
                hasDescription: false);
            using (examined.PushKsGroup("ZState", KsExaminePriority.State))
                examined.PushMarkup("state reference");
            using (examined.PushKsGroup("AHint", KsExaminePriority.Hint))
                examined.PushMarkup("hint reference");
            examined.PushMarkup("upstream default reference");

            SEntMan.EventBus.RaiseLocalEvent(weaponUid, examined);
            var text = examined.GetTotalMessage().ToMarkup();
            var order = new[] { "state reference", baneLine, "hint reference", "upstream default reference" };
            var positions = order.Select(line => text.IndexOf(line, System.StringComparison.Ordinal)).ToArray();

            Assert.That(positions, Does.Not.Contain(-1), $"A line is missing from the examine text:\n{text}");
            Assert.That(positions, Is.Ordered,
                $"The bane line must sit in the Property band, between State and Hint:\n{text}");
        });
    }

    [Test]
    public async Task ExamineLineIsHiddenOutsideDetailsRange()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var near = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            var far = new EntityCoordinates(testMap.Grid, 8f, 0.5f);
            var weaponUid = SEntMan.SpawnEntity(_weapon, near);
            var nearUser = SEntMan.SpawnEntity(null, near);
            var farUser = SEntMan.SpawnEntity(null, far);
            var examine = SEntMan.System<ExamineSystemShared>();

            var nearText = examine.GetExamineText(weaponUid, nearUser).ToMarkup();
            var farText = examine.GetExamineText(weaponUid, farUser).ToMarkup();
            var target = Loc.GetString(SEntMan.GetComponent<KsBaneComponent>(weaponUid).TargetName);
            var baneLine = FormattedMessage.FromMarkupOrThrow(Loc.GetString("ks-bane-examine", ("target", target))).ToMarkup();

            Assert.That(nearText, Does.Contain(baneLine), "The bane line shows in details range.");
            Assert.That(farText, Does.Not.Contain(baneLine), "The bane line must not show outside details range.");
        });
    }
}
