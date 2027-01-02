#nullable enable
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests.Helpers;
using Content.Server._KS14.McqDialogue;
using Content.Shared._KS14.McqDialogue;
using Content.Shared.Interaction;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.McqDialogue;

/// <summary>
///     A conversation answered through a real client's dialogue UI, which sends each answer and then closes, so that
///         the two arrive in the order the server sees them in play.
/// </summary>
[TestFixture]
[TestOf(typeof(KsConversationSystem))]
public sealed class KsConversationClientTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _speaker = "KsTestConversationClientSpeaker";
    private static readonly EntProtoId Human = "MobHuman";

    private const int StepCount = 3;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestConversationClientSpeaker
  components:
  - type: KsConversation
    steps:
    - prompt: ks-mcqdialogue-default-title
      options:
      - text: ks-specific-orevent-excavate-yes
    - prompt: ks-mcqdialogue-default-prompt
      options:
      - text: ks-specific-orevent-excavate-yes
    - prompt: ks-specific-orevent-excavate-prompt
      options:
      - text: ks-specific-orevent-excavate-yes
";

    /// <summary>
    ///     Answers whatever dialogue the client has open, as its option's button does.
    /// </summary>
    private bool TryAnswerOnClient()
    {
        var userInterfaceSystem = CEntMan.System<SharedUserInterfaceSystem>();
        var dialogueEnumerator = CEntMan.EntityQueryEnumerator<ActiveMcqDialogueComponent>();
        while (dialogueEnumerator.MoveNext(out var dialogueUid, out _))
        {
            if (!userInterfaceSystem.TryGetOpenUi(dialogueUid, McqDialogueUiKey.Key, out var bui))
                continue;

            bui.SendPredictedMessage(new McqDialogueDataSelectedMessage("0"));
            bui.Close();
            return true;
        }

        return false;
    }

    [Test]
    public async Task AnsweringThroughTheUiFinishes()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid speaker = default;
        EntityUid user = default;
        await Server.WaitPost(() =>
        {
            speaker = SEntMan.SpawnEntity(_speaker, new EntityCoordinates(testMap.Grid, new Vector2(0.5f, 0.5f)));
            SEntMan.EnsureComponent<TestListenerComponent>(speaker);
            user = SEntMan.SpawnEntity(Human, new EntityCoordinates(testMap.Grid, new Vector2(0.5f, 1.5f)));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, user);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitPost(() => SEntMan.System<SharedInteractionSystem>().InteractionActivate(user, speaker));

        for (var step = 0; step < StepCount; step++)
        {
            await Pair.RunTicksSync(15);
            await Client.WaitPost(() => Assert.That(TryAnswerOnClient(), $"the client has question {step} open"));
        }

        await Pair.RunTicksSync(15);

        await Server.WaitAssertion(() =>
        {
            var events = SEntMan.System<KsConversationFinishedListenerSystem>().GetEvents(speaker);
            Assert.That(events, Is.EqualTo(new List<KsConversationFinishedEvent> { new(user) }));
        });
    }
}
