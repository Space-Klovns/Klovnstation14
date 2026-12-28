#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Content.Client.Chat.UI;
using Content.Client.UserInterface.Systems.Chat;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Chat;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Chat;

/// <summary>
///     A speech bubble that is hidden, behind a wall or because its speaker is gone, still goes away. Hidden controls get
///         no frame updates, which is where a bubble times itself out.
/// </summary>
[TestOf(typeof(ChatUIController))]
public sealed class KsHiddenSpeechBubbleTest : GameTest
{
    public override PoolSettings PoolSettings => new()
    {
        Dirty = true,
        Connected = true,
        DummyTicker = false,
        InLobby = false,
    };

    [Test]
    public async Task AHiddenBubbleIsRemoved([Values] bool speakerDeleted)
    {
        var speakerUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            var playerUid = Server.PlayerMan.Sessions.Single().AttachedEntity!.Value;
            speakerUid = SEntMan.SpawnEntity(null, SEntMan.GetComponent<TransformComponent>(playerUid).Coordinates);
        });
        await RunUntilSynced();

        // An emote's bubble shows its text as it is, with no speaker markup needed.
        await Client.WaitPost(() => ChatController.ProcessChatMessage(
            new ChatMessage(ChatChannel.Emotes, "waves", "waves", SEntMan.GetNetEntity(speakerUid), null)));

        SpeechBubble? bubble = null;
        for (var i = 0; i < 30 && bubble == null; i++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => bubble = GetBubble());
        }

        Assert.That(bubble, Is.Not.Null, "precondition: the bubble was shown");

        if (speakerDeleted)
            await Server.WaitPost(() => SEntMan.DeleteEntity(speakerUid));
        else
            await Client.WaitPost(() => bubble!.FadeNow());

        // A bubble's lifetime is in real time.
        for (var i = 0; i < 200 && !bubble!.Disposed; i++)
        {
            await Client.WaitPost(() => bubble.Visible = false);
            await Pair.RunTicksSync(1);
            await Task.Delay(10);
        }

        Assert.That(bubble!.Disposed, Is.True, "the hidden bubble was never removed");
        await Client.WaitAssertion(() => Assert.That(GetBubble(), Is.Null));
    }

    private ChatUIController ChatController => Client.Resolve<IUserInterfaceManager>().GetUIController<ChatUIController>();

    private SpeechBubble? GetBubble()
    {
        // Read from the controller, since a headless client's screen need not have the bubbles' container in it.
        var activeBubbles = (Dictionary<EntityUid, List<SpeechBubble>>)typeof(ChatUIController)
            .GetField("_activeSpeechBubbles", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(ChatController)!;
        return activeBubbles.Values.SelectMany(bubbles => bubbles).SingleOrDefault();
    }
}
