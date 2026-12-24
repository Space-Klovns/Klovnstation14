using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests.Helpers;
using Content.Server._KS14.Construction.Completions;
using Content.Shared._KS14.Klovnmed.Emotes;
using Content.Shared._KS14.Klovnmed.Dismemberment;
using Content.Shared.Body;
using Content.Shared.Chat;
using Content.Shared.Chat.Prototypes;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Klovnmed;

/// <summary>
///     Which species lose which emotes with their head is content, so this uses the live species.
/// </summary>
[TestOf(typeof(KsOrganEmoteBlockerSystem))]
public sealed class KsOrganEmoteBlockerTest : GameTest
{
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Slime = "MobSlimePerson";
    private static readonly ProtoId<EmotePrototype> Scream = "Scream";
    private static readonly ProtoId<EmotePrototype> Gasp = "Gasp";
    private static readonly ProtoId<EmotePrototype> Clap = "Clap";
    private static readonly ProtoId<OrganCategoryPrototype> Head = "Head";

    [Test]
    public async Task HeadlessCannotVocalise()
    {
        var testMap = await Pair.CreateTestMap();
        var humanUid = EntityUid.Invalid;
        var slimeUid = EntityUid.Invalid;

        await Server.WaitAssertion(() =>
        {
            humanUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            slimeUid = SEntMan.SpawnEntity(Slime, testMap.GridCoords);

            Assert.That(Emote(humanUid, Scream), Is.True, "a whole human should be able to scream");

            var dismembermentSystem = SEntMan.System<DismembermentSystem>();
            foreach (var bodyUid in new[] { humanUid, slimeUid })
            {
                var headUid = SEntMan.GetComponent<BodyComponent>(bodyUid).PresentOrganCategories[Head].Owner;
                dismembermentSystem.DismemberPart(bodyUid, headUid);
            }
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<BodyComponent>(humanUid).PresentOrganCategories.ContainsKey(Head), Is.False,
                "the test needs a headless human");

            Assert.Multiple(() =>
            {
                Assert.That(Emote(humanUid, Scream), Is.False, "a headless human screamed");
                Assert.That(Emote(humanUid, Gasp), Is.False, "a headless human gasped");
                Assert.That(Emote(humanUid, Clap), Is.True, "losing a head should not stop clapping");
                Assert.That(Emote(slimeUid, Scream), Is.True, "slimes don't need a head to scream");
            });
        });
    }

    /// <summary>
    ///     Surgery makes the patient scream as the head comes off, which takes a head.
    /// </summary>
    [Test]
    public async Task SurgicalBeheadingStillScreams()
    {
        var testMap = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var humanUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            SEntMan.EnsureComponent<TestListenerComponent>(humanUid);

            var takeOrgan = new TakeOrgan { Category = Head, Emote = Scream };
            SEntMan.EntitySysManager.DependencyCollection.InjectDependencies(takeOrgan, oneOff: true);
            takeOrgan.PerformAction(humanUid, null, SEntMan);

            Assert.That(SEntMan.GetComponent<BodyComponent>(humanUid).PresentOrganCategories.ContainsKey(Head), Is.False,
                "the test needs the head to come off");
            Assert.That(SEntMan.System<KsTestEmoteListenerSystem>().Count(humanUid, ev => ev.Emote.ID == Scream), Is.EqualTo(1),
                "the patient should scream as their head is taken off");
        });
    }

    private bool Emote(EntityUid uid, ProtoId<EmotePrototype> emote)
    {
        return SEntMan.System<SharedChatSystem>().TryEmoteWithoutChat(uid, emote.Id, ignoreActionBlocker: true);
    }
}

public sealed partial class KsTestEmoteListenerSystem : TestListenerSystem<EmoteEvent>;
