#nullable enable
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Burning;
using Content.Shared.Examine;
using Content.Shared.Localizations;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Burning;

/// <summary>
///     Something that changes when it meets fire says into what, in the examiner's language.
/// </summary>
[TestFixture]
[TestOf(typeof(KsItemBurningSystem))]
public sealed class KsTransformOnBurnExamineTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId Unfired = "KsSpearGiantslayerUnfired";

    [TestCase("en-US")]
    [TestCase("ru-RU")]
    public async Task ExamineHintNamesTheResultInTheExaminersLanguage(string culture)
    {
        await Server.WaitAssertion(() =>
        {
            var examineSystem = SEntMan.EntitySysManager.GetEntitySystem<ExamineSystemShared>();
            var contentLocalization = Server.ResolveDependency<ContentLocalizationManager>();
            var itemUid = SEntMan.SpawnEntity(Unfired, MapCoordinates.Nullspace);
            var userUid = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            var resultId = SEntMan.GetComponent<KsTransformOnBurnComponent>(itemUid).Prototype;

            string text;
            string resultName;
            string expectedLine;
            using (contentLocalization.BeginCultureScope(culture))
            {
                text = examineSystem.GetExamineText(itemUid, userUid).ToMarkup();
                resultName = contentLocalization.GetLocalizedPrototypeName(Server.ProtoMan.Index(resultId));
                expectedLine = Loc.GetString("ks-transform-on-burn-examine", ("result", resultName));
            }

            Assert.That(resultName, Is.Not.Empty);
            Assert.That(text, Does.Contain(expectedLine), $"The hint must name the result in {culture}.");
            Assert.That(text, Does.Not.Contain("ks-transform-on-burn-examine"), "The hint's message is missing.");
        });
    }

    [Test]
    public async Task HintNamesDifferInTheTwoLanguages()
    {
        await Server.WaitAssertion(() =>
        {
            var contentLocalization = Server.ResolveDependency<ContentLocalizationManager>();
            var resultPrototype = Server.ProtoMan.Index(SEntMan.GetComponent<KsTransformOnBurnComponent>(
                SEntMan.SpawnEntity(Unfired, MapCoordinates.Nullspace)).Prototype);

            string english;
            string russian;
            using (contentLocalization.BeginCultureScope("en-US"))
                english = contentLocalization.GetLocalizedPrototypeName(resultPrototype);
            using (contentLocalization.BeginCultureScope("ru-RU"))
                russian = contentLocalization.GetLocalizedPrototypeName(resultPrototype);

            Assert.That(english, Is.Not.EqualTo(russian), "The probe needs a result that is named differently per language.");
        });
    }
}
