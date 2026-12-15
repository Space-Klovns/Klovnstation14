#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Burning;
using Content.Shared._KS14.Examine;
using Content.Shared.Examine;
using Content.Shared.Localizations;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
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

    [Test]
    public async Task ExamineHintNamesTheResultInEachLanguageAndSortsAsAHint()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var examineSystem = SEntMan.EntitySysManager.GetEntitySystem<ExamineSystemShared>();
            var contentLocalization = Server.ResolveDependency<ContentLocalizationManager>();
            var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            var itemUid = SEntMan.SpawnEntity(Unfired, coordinates);
            var userUid = SEntMan.SpawnEntity(null, coordinates);

            var texts = new System.Collections.Generic.Dictionary<string, string>();
            foreach (var culture in new[] { "en-US", "ru-RU" })
            {
                using (contentLocalization.BeginCultureScope(culture))
                    texts[culture] = examineSystem.GetExamineText(itemUid, userUid).ToMarkup();
            }

            Assert.Multiple(() =>
            {
                Assert.That(texts["en-US"], Does.Contain("Fire or lava would forge it into"));
                Assert.That(texts["ru-RU"], Does.Contain("Огонь или лава перекуют это"));
                Assert.That(texts["en-US"].Split('\n').Length, Is.GreaterThan(1),
                    "The real examine text includes the description and upstream item line, not just the fork hint.");
                Assert.That(texts["en-US"], Is.Not.EqualTo(texts["ru-RU"]),
                    "The examine hint must follow the examiner's culture.");
            });

            // The hint is pushed in the Hint band: below State/Property and above an upstream line.
            var examined = new ExaminedEvent(new FormattedMessage(), itemUid, userUid, isInDetailsRange: true,
                hasDescription: false);
            using (examined.PushKsGroup("ZState", KsExaminePriority.State))
                examined.PushMarkup("state reference");
            using (examined.PushKsGroup("ZProperty", KsExaminePriority.Property))
                examined.PushMarkup("property reference");
            examined.PushMarkup("upstream default reference");

            SEntMan.EventBus.RaiseLocalEvent(itemUid, examined);
            var sorted = examined.GetTotalMessage().ToMarkup();
            var order = new[]
            {
                "state reference", "property reference", "Fire or lava would forge it into",
                "upstream default reference"
            };
            var positions = order.Select(line => sorted.IndexOf(line, System.StringComparison.Ordinal)).ToArray();

            Assert.That(positions, Does.Not.Contain(-1), $"A line is missing from the examine text:\n{sorted}");
            Assert.That(positions, Is.Ordered, $"The hint must sit in the Hint band:\n{sorted}");
        });
    }

    [Test]
    public async Task ExamineHintIsHiddenOutsideDetailsRange()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var near = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            var far = new EntityCoordinates(testMap.Grid, 8f, 0.5f);
            var itemUid = SEntMan.SpawnEntity(Unfired, near);
            var nearUser = SEntMan.SpawnEntity(null, near);
            var farUser = SEntMan.SpawnEntity(null, far);
            var examine = SEntMan.System<ExamineSystemShared>();

            Assert.That(examine.GetExamineText(itemUid, nearUser).ToMarkup(),
                Does.Contain("Fire or lava would forge it into"));
            Assert.That(examine.GetExamineText(itemUid, farUser).ToMarkup(),
                Does.Not.Contain("Fire or lava would forge it into"),
                "The transform hint must not show outside details range.");
        });
    }
}
