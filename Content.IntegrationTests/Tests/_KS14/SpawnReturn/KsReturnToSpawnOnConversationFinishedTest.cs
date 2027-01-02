#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.McqDialogue;
using Content.Server._KS14.SpawnReturn;
using Content.Server._KS14.Speczones;
using Content.Server.Spawners.Components;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.McqDialogue;
using Content.Shared.CCVar;
using Content.Shared.Interaction;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.SpawnReturn;

/// <summary>
///     Seeing a conversation with a <see cref="KsReturnToSpawnOnConversationFinishedComponent"/> speaker through takes
///         that user, and nobody else, back to the station.
/// </summary>
[TestFixture]
[TestOf(typeof(KsReturnToSpawnOnConversationFinishedSystem))]
public sealed class KsReturnToSpawnOnConversationFinishedTest : KsSpawnReturnTestBase
{
    private readonly EntProtoId _returningSpeaker = "KsSpawnReturnTestSpeaker";
    private readonly EntProtoId _plainSpeaker = "KsSpawnReturnTestPlainSpeaker";

    private const string OptionId = "0";

    [TestPrototypes]
    private const string SpeakerPrototypes = @"
- type: entity
  id: KsSpawnReturnTestPlainSpeaker
  components:
  - type: KsConversation
    steps:
    - prompt: ks-mcqdialogue-default-title
      options:
      - text: ks-specific-orevent-excavate-yes
    - prompt: ks-mcqdialogue-default-prompt
      options:
      - text: ks-specific-orevent-excavate-yes

- type: entity
  parent: KsSpawnReturnTestPlainSpeaker
  id: KsSpawnReturnTestSpeaker
  components:
  - type: KsReturnToSpawnOnConversationFinished
";

    private EntityUid _podUid;
    private EntityUid _bodyUid;
    private EntityUid? _awayGridUid;

    /// <summary>
    ///     The connected player away from a station that has a cryosleep pod for them.
    /// </summary>
    private async Task SetUpAway()
    {
        await SetUpRound();
        await OverrideCVar(Side.Server, KsCCVars.ForcedSpawnPriority, "cryosleep");
        await Server.WaitPost(() => _podUid = SpawnOnStation(PodPrototype, 1));

        _bodyUid = await SpawnPlayerBody();
        await Server.WaitPost(() => _awayGridUid = GridOf(_bodyUid));
    }

    private async Task<EntityUid> SpawnSpeaker(EntProtoId prototype)
    {
        EntityUid speakerUid = default;
        await Server.WaitPost(() => speakerUid = SEntMan.SpawnEntity(prototype,
            SEntMan.GetComponent<TransformComponent>(_bodyUid).Coordinates));
        return speakerUid;
    }

    private async Task Talk(EntityUid userUid, EntityUid speakerUid)
    {
        await Server.WaitPost(() => Server.System<SharedInteractionSystem>().InteractionActivate(userUid, speakerUid));
        await Pair.RunTicksSync(15);
    }

    /// <summary>
    ///     Answers the connected player's dialogue through its UI, which sends the answer and then closes.
    /// </summary>
    private async Task Answer()
    {
        await Client.WaitAssertion(() =>
        {
            var bui = OpenDialogueUi();
            bui.SendPredictedMessage(new McqDialogueDataSelectedMessage(OptionId));
            bui.Close();
        });
        await Pair.RunTicksSync(15);
    }

    private BoundUserInterface OpenDialogueUi()
    {
        var userInterfaceSystem = CEntMan.System<SharedUserInterfaceSystem>();
        var dialogueEnumerator = CEntMan.EntityQueryEnumerator<ActiveMcqDialogueComponent>();
        while (dialogueEnumerator.MoveNext(out var dialogueUid, out _))
        {
            if (userInterfaceSystem.TryGetOpenUi(dialogueUid, McqDialogueUiKey.Key, out var bui))
                return bui;
        }

        Assert.Fail("The client has no dialogue open.");
        return null!;
    }

    private async Task SeeThrough(EntityUid speakerUid)
    {
        await Talk(_bodyUid, speakerUid);
        await Answer();
        await Answer();
    }

    private async Task AssertReturned(string message)
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsIn(_bodyUid, _podUid), message);
            Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(_bodyUid), "in the same body");
        });
    }

    private async Task AssertStillAway(EntityUid bodyUid, string message)
    {
        await Server.WaitAssertion(() => Assert.That(GridOf(bodyUid), Is.EqualTo(_awayGridUid), message));
    }

    [Test]
    public async Task SeeingItThroughReturnsTheUser()
    {
        await SetUpAway();
        var speakerUid = await SpawnSpeaker(_returningSpeaker);

        await SeeThrough(speakerUid);

        await AssertReturned("the user is returned");
    }

    [Test]
    public async Task AFailedReturnSaysSoAndCanBeRetried()
    {
        await SetUpAway();
        await OverrideCVar(Side.Server, CCVars.ArrivalsShuttles, false);
        var speakerUid = await SpawnSpeaker(_returningSpeaker);

        // Nowhere to go: no pod, no late-join or observer point, and every grid in a speczone.
        await Server.WaitPost(() =>
        {
            SEntMan.DeleteEntity(_podUid);

            foreach (var point in SEntMan.AllEntities<SpawnPointComponent>().ToList())
            {
                if (point.Comp.SpawnType is SpawnPointType.Observer or SpawnPointType.LateJoin)
                    SEntMan.DeleteEntity(point.Owner);
            }

            foreach (var grid in SEntMan.AllEntities<MapGridComponent>().ToList())
            {
                var mapUid = SEntMan.GetComponent<TransformComponent>(grid.Owner).MapUid!.Value;
                SEntMan.EnsureComponent<SpeczoneComponent>(mapUid);
            }
        });

        await SeeThrough(speakerUid);

        await AssertStillAway(_bodyUid, "precondition: there is nowhere to go");
        await Client.WaitAssertion(() =>
        {
            var expected = Client.ResolveDependency<ILocalizationManager>().GetString("ks-spawn-return-failed");
            var labels = CEntMan.System<Content.Client.Popups.PopupSystem>().WorldLabels.Select(label => label.Text);
            Assert.That(labels, Does.Contain(expected), "the user is told");
        });

        await Server.WaitPost(() => SpawnOnStation(LateJoinPrototype, 7));
        await SeeThrough(speakerUid);

        await Server.WaitAssertion(() => Assert.That(GridOf(_bodyUid), Is.EqualTo(StationGridUid), "the retry returns them"));
    }

    [Test]
    public async Task ClosingEarlyLeavesTheUser()
    {
        await SetUpAway();
        var speakerUid = await SpawnSpeaker(_returningSpeaker);
        await Talk(_bodyUid, speakerUid);
        await Answer();

        await Client.WaitAssertion(() => OpenDialogueUi().Close());
        await Pair.RunTicksSync(15);

        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<KsConversationComponent>(speakerUid).Progress,
            Is.Empty, "precondition: the conversation was given up"));
        await AssertStillAway(_bodyUid, "closing early moves nobody");

        // Control: the same speaker, seen through.
        await SeeThrough(speakerUid);
        await AssertReturned("precondition: this speaker does return people");
    }

    [Test]
    public async Task AnOrdinaryConversationMovesNobody()
    {
        await SetUpAway();
        var plainSpeakerUid = await SpawnSpeaker(_plainSpeaker);

        await SeeThrough(plainSpeakerUid);

        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<KsConversationComponent>(plainSpeakerUid).Progress,
            Is.Empty, "precondition: the conversation was finished"));
        await AssertStillAway(_bodyUid, "an ordinary conversation moves nobody");

        // Control: the same player can be returned by a speaker that does.
        await SeeThrough(await SpawnSpeaker(_returningSpeaker));
        await AssertReturned("precondition: the player can be returned");
    }

    [Test]
    public async Task OnlyTheOneWhoFinishedLeaves()
    {
        await SetUpAway();
        var speakerUid = await SpawnSpeaker(_returningSpeaker);

        var otherSession = await Server.AddDummySession();
        EntityUid otherUid = default;
        await Server.WaitPost(() =>
        {
            otherUid = SpawnAwayBody();
            Server.PlayerMan.SetAttachedEntity(otherSession, otherUid);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitPost(() => _awayGridUid = GridOf(otherUid));

        await Talk(otherUid, speakerUid);
        await Talk(_bodyUid, speakerUid);
        await Server.WaitAssertion(() => Assert.That(
            SEntMan.GetComponent<KsConversationComponent>(speakerUid).Progress.Keys.OrderBy(uid => uid.Id),
            Is.EqualTo(new[] { _bodyUid, otherUid }.OrderBy(uid => uid.Id)),
            "precondition: both are talking"));

        await Answer();
        await Answer();

        await AssertReturned("the one who finished is returned");
        await AssertStillAway(otherUid, "the one still talking stays");
    }
}
