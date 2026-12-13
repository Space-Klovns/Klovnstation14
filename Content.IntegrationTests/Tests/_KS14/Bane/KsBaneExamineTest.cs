#nullable enable
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Bane;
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

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestBaneExamineWeapon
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
    public async Task DamageVerbCarriesTheBaneNumbers()
    {
        await Server.WaitAssertion(() =>
        {
            var weaponUid = SEntMan.SpawnEntity(_weapon, MapCoordinates.Nullspace);
            var userUid = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);

            var damageEvent = new DamageExamineEvent(new FormattedMessage(), userUid);
            SEntMan.EventBus.RaiseLocalEvent(weaponUid, ref damageEvent);
            var verbText = damageEvent.Message.ToMarkup();

            // Read from the weapon, so retuning it doesn't break the test.
            var bane = SEntMan.GetComponent<KsBaneComponent>(weaponUid);
            var damage = SEntMan.System<DamageableSystem>().ApplyUniversalAllModifiers(bane.Damage);
            Assert.That(damage.DamageDict, Is.Not.Empty, "The bane adds nothing, so this proves nothing.");

            foreach (var (damageTypeId, amount) in damage.DamageDict)
            {
                var line = Loc.GetString("damage-value",
                    ("type", Server.ProtoMan.Index<DamageTypePrototype>(damageTypeId).LocalizedName),
                    ("amount", amount));
                Assert.That(verbText, Does.Contain(line), "The Damage verb must list what the bane adds, exactly.");
            }

            Assert.That(verbText, Does.Contain(Loc.GetString(bane.TargetName)),
                "The Damage verb must say what the bane is against.");
        });
    }

    [Test]
    public async Task ExamineTextHasOneLineNamingTheTarget()
    {
        await Server.WaitAssertion(() =>
        {
            var weaponUid = SEntMan.SpawnEntity(_weapon, MapCoordinates.Nullspace);
            var userUid = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);

            var text = SEntMan.System<ExamineSystemShared>().GetExamineText(weaponUid, userUid).ToMarkup();
            var target = Loc.GetString(SEntMan.GetComponent<KsBaneComponent>(weaponUid).TargetName);

            Assert.That(text, Does.Contain(Loc.GetString("ks-bane-examine", ("target", target))));
            Assert.That(text.Split('\n'), Has.Length.EqualTo(1), "The bane note must be a single line.");
        });
    }
}
