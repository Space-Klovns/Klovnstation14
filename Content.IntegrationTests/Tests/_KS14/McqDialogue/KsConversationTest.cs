#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests.Helpers;
using Content.Server._KS14.McqDialogue;
using Content.Shared._KS14.McqDialogue;
using Content.Shared.Interaction;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.McqDialogue;

public sealed class KsConversationFinishedListenerSystem : TestListenerSystem<KsConversationFinishedEvent>;

/// <summary>
///     A <see cref="KsConversationComponent"/> speaker asks its questions in turn, and raises
///         <see cref="KsConversationFinishedEvent"/> only for a user who answers them all in one go.
/// </summary>
[TestFixture]
[TestOf(typeof(KsConversationSystem))]
public sealed class KsConversationTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly EntProtoId _speaker = "KsTestConversationSpeaker";
    private static readonly EntProtoId Human = "MobHuman";

    private static readonly LocId Title = "ks-mcqdialogue-surgery";
    private static readonly LocId FirstPrompt = "ks-mcqdialogue-default-title";
    private static readonly LocId SecondPrompt = "ks-mcqdialogue-default-prompt";
    private static readonly LocId ThirdPrompt = "ks-specific-orevent-excavate-prompt";
    private static readonly LocId ReplyPrompt = "ks-specific-orevent-excavate-title";

    private const string PlainOption = "0";
    private const string RepliedOption = "1";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestConversationSpeaker
  components:
  - type: KsConversation
    settings:
      title: ks-mcqdialogue-surgery
      range: 4
    steps:
    - prompt: ks-mcqdialogue-default-title
      options:
      - text: ks-specific-orevent-excavate-yes
      - text: ks-specific-orevent-excavate-no
        reply: ks-specific-orevent-excavate-title
    - prompt: ks-mcqdialogue-default-prompt
      options:
      - text: ks-specific-orevent-excavate-yes
    - prompt: ks-specific-orevent-excavate-prompt
      options:
      - text: ks-specific-orevent-excavate-yes
      - text: ks-specific-orevent-excavate-no
";

    private EntityUid _grid;
    private EntityUid _speakerUid;

    private async Task SetUpAsync()
    {
        var testMap = await Pair.CreateTestMap();
        _grid = testMap.Grid;

        await Server.WaitPost(() =>
        {
            _speakerUid = SEntMan.SpawnEntity(_speaker, new EntityCoordinates(_grid, new Vector2(0.5f, 0.5f)));
            SEntMan.EnsureComponent<TestListenerComponent>(_speakerUid);
        });
    }

    /// <summary>
    ///     A human next to the speaker, with a player.
    /// </summary>
    private async Task<(EntityUid User, ICommonSession Session)> AddUserAsync()
    {
        var session = await Server.AddDummySession();
        EntityUid user = default;
        await Server.WaitPost(() =>
        {
            user = SEntMan.SpawnEntity(Human, new EntityCoordinates(_grid, new Vector2(0.5f, 1.5f)));
            Server.PlayerMan.SetAttachedEntity(session, user);
        });

        await Pair.RunTicksSync(5);
        return (user, session);
    }

    private async Task TalkAsync(EntityUid user)
    {
        await Server.WaitPost(() => SEntMan.System<SharedInteractionSystem>().InteractionActivate(user, _speakerUid));
        await Pair.RunTicksSync(2);
    }

    /// <summary>
    ///     The dialogues now open for the user.
    /// </summary>
    private List<EntityUid> Dialogues(EntityUid user)
    {
        var dialogues = new List<EntityUid>();
        var dialogueEnumerator = SEntMan.EntityQueryEnumerator<ActiveMcqDialogueComponent>();
        while (dialogueEnumerator.MoveNext(out var uid, out var dialogueComponent))
        {
            if (dialogueComponent.User == user && !SEntMan.IsQueuedForDeletion(uid))
                dialogues.Add(uid);
        }

        return dialogues;
    }

    private McqDialogueBoundUserInterfaceState State(EntityUid user)
    {
        var dialogues = Dialogues(user);
        Assert.That(dialogues, Has.Count.EqualTo(1), "precondition: the user has one dialogue open");
        Assert.That(SEntMan.System<SharedUserInterfaceSystem>().TryGetUiState<McqDialogueBoundUserInterfaceState>(
            dialogues[0], McqDialogueUiKey.Key, out var state), "precondition: which has a state");
        return state!;
    }

    private async Task AssertPromptAsync(EntityUid user, LocId prompt, string message)
    {
        await Server.WaitAssertion(() => Assert.That(State(user).Prompt, Is.EqualTo(prompt), message));
    }

    /// <summary>
    ///     As the dialogue's UI sends an answer.
    /// </summary>
    private void SendAnswer(EntityUid dialogue, EntityUid user, string optionId)
    {
        SEntMan.EventBus.RaiseLocalEvent(dialogue, new McqDialogueDataSelectedMessage(optionId) { Actor = user, UiKey = McqDialogueUiKey.Key });
    }

    /// <summary>
    ///     As the dialogue's UI closes, which it also does after each answer.
    /// </summary>
    private void SendClose(EntityUid dialogue, EntityUid user)
    {
        SEntMan.EventBus.RaiseLocalEvent(dialogue, new CloseBoundInterfaceMessage { Actor = user, UiKey = McqDialogueUiKey.Key });
    }

    private async Task AnswerAsync(EntityUid user, string optionId = PlainOption)
    {
        await Server.WaitPost(() => SendAnswer(Dialogues(user).Single(), user, optionId));
        await Pair.RunTicksSync(2);
    }

    private IEnumerable<EntityUid> FinishedUsers()
    {
        return SEntMan.System<KsConversationFinishedListenerSystem>()
            .GetEvents(_speakerUid)
            .Select(finishedEvent => finishedEvent.User);
    }

    private KsConversationComponent Conversation => SEntMan.GetComponent<KsConversationComponent>(_speakerUid);

    [Test]
    public async Task AnsweringEveryQuestionFinishesOnce()
    {
        await SetUpAsync();
        var (user, _) = await AddUserAsync();
        await TalkAsync(user);
        await Server.WaitAssertion(() => Assert.That(State(user).Title, Is.EqualTo(Title), "the speaker's settings apply"));

        await AssertPromptAsync(user, FirstPrompt, "it starts at the first question");
        await AnswerAsync(user);
        await AssertPromptAsync(user, SecondPrompt, "an answer moves on");
        await AnswerAsync(user);
        await AssertPromptAsync(user, ThirdPrompt, "to the last");
        await Server.WaitAssertion(() => Assert.That(FinishedUsers(), Is.Empty, "not finished before the last answer"));
        await AnswerAsync(user, RepliedOption);

        await Server.WaitAssertion(() =>
        {
            Assert.That(FinishedUsers(), Is.EqualTo(new[] { user }), "finished once, for that user");
            Assert.That(Dialogues(user), Is.Empty, "nothing else is asked");
            Assert.That(Conversation.Progress, Is.Empty, "and nothing is kept");
        });
    }

    [Test]
    public async Task ClosingPartWayStartsOver()
    {
        await SetUpAsync();
        var (user, _) = await AddUserAsync();
        await TalkAsync(user);
        await AnswerAsync(user);

        await Server.WaitPost(() => SendClose(Dialogues(user).Single(), user));
        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Conversation.Progress, Is.Empty, "closing forgets the progress");
            Assert.That(FinishedUsers(), Is.Empty, "and finishes nothing");
        });

        await TalkAsync(user);
        await AssertPromptAsync(user, FirstPrompt, "the next talk starts at the beginning");
    }

    /// <summary>
    ///     The UI closes after sending each answer, so the answered dialogue's close arrives once the next one is open.
    /// </summary>
    [Test]
    public async Task TheCloseFollowingAnAnswerKeepsTheProgress()
    {
        await SetUpAsync();
        var (user, _) = await AddUserAsync();
        await TalkAsync(user);

        await Server.WaitPost(() =>
        {
            var answered = Dialogues(user).Single();
            SendAnswer(answered, user, PlainOption);
            SendClose(answered, user);
        });
        await Pair.RunTicksSync(2);

        await AssertPromptAsync(user, SecondPrompt, "precondition: the next question is open");
        await AnswerAsync(user);
        await AssertPromptAsync(user, ThirdPrompt, "and answering it still counts");
    }

    [Test]
    public async Task EachUserKeepsTheirOwnPlace()
    {
        await SetUpAsync();
        var (first, _) = await AddUserAsync();
        var (second, _) = await AddUserAsync();

        await TalkAsync(first);
        await AnswerAsync(first);
        await AnswerAsync(first);
        await TalkAsync(second);

        await AssertPromptAsync(first, ThirdPrompt, "the first user is on the last question");
        await AssertPromptAsync(second, FirstPrompt, "while the second starts");

        await AnswerAsync(second);
        await AnswerAsync(first);

        await AssertPromptAsync(second, SecondPrompt, "the second moved on by one");
        await Server.WaitAssertion(() => Assert.That(FinishedUsers(), Is.EqualTo(new[] { first }), "and only the first finished"));
    }

    [Test]
    public async Task AnOptionNotOfferedDoesNothing()
    {
        await SetUpAsync();
        var (user, _) = await AddUserAsync();
        await TalkAsync(user);

        await AnswerAsync(user, "7");

        await AssertPromptAsync(user, FirstPrompt, "the same question stays open");
        await Server.WaitAssertion(() => Assert.That(Conversation.Progress[user].Step, Is.Zero, "with no progress made"));
    }

    [Test]
    public async Task AReplyReplacesTheNextPrompt()
    {
        await SetUpAsync();
        var (user, _) = await AddUserAsync();
        await TalkAsync(user);

        await AnswerAsync(user, RepliedOption);
        await AssertPromptAsync(user, ReplyPrompt, "the reply is asked instead of the second prompt");
        await AnswerAsync(user);
        await AssertPromptAsync(user, ThirdPrompt, "and only that once");
    }

    /// <summary>
    ///     The speaker's range is 4 m, so 3 m is the control that it isn't the default 2 m.
    /// </summary>
    [TestCase(3f, false)]
    [TestCase(6f, true)]
    public async Task WalkingOutOfRangeLosesTheProgress(float distance, bool lost)
    {
        await SetUpAsync();
        var (user, _) = await AddUserAsync();
        await TalkAsync(user);
        await AnswerAsync(user);

        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetCoordinates(user,
            new EntityCoordinates(_grid, new Vector2(0.5f, 0.5f + distance))));
        await Pair.RunTicksSync(Server.ResolveDependency<IGameTiming>().TickRate);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Dialogues(user), lost ? Is.Empty : Has.Count.EqualTo(1), "the dialogue");
            Assert.That(Conversation.Progress, lost ? Is.Empty : Has.Count.EqualTo(1), "and the progress");
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task LosingTheBodyLosesTheProgress(bool delete)
    {
        await SetUpAsync();
        var (user, session) = await AddUserAsync();
        await TalkAsync(user);
        await AnswerAsync(user);

        await Server.WaitPost(() =>
        {
            if (delete)
                SEntMan.DeleteEntity(user);
            else
                Server.PlayerMan.SetAttachedEntity(session, null);
        });
        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Conversation.Progress, Is.Empty, "the progress is forgotten");
            Assert.That(Dialogues(user), Is.Empty, "and no dialogue is left to come back to");
        });
    }

    [Test]
    public async Task RemovingTheSpeakerComponentClosesItsDialogues()
    {
        await SetUpAsync();
        var (user, _) = await AddUserAsync();
        await TalkAsync(user);

        await Server.WaitPost(() => SEntMan.RemoveComponent<KsConversationComponent>(_speakerUid));
        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() => Assert.That(Dialogues(user), Is.Empty));
    }

    [Test]
    public async Task ABodyWithNoPlayerIsAskedNothing()
    {
        await SetUpAsync();
        EntityUid user = default;
        await Server.WaitPost(() => user = SEntMan.SpawnEntity(Human, new EntityCoordinates(_grid, new Vector2(0.5f, 1.5f))));

        await TalkAsync(user);

        await Server.WaitAssertion(() => Assert.That(Dialogues(user), Is.Empty));
    }
}
