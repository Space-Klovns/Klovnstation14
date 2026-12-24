using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Content.Client.Chat.UI;
using Content.Client.UserInterface.Systems.Chat;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Chat;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Networking;

/// <summary>
///     A speech bubble holds the entity world it was made in and only dies while the game screen draws it, so a
///     disconnect has to drop it: it would otherwise keep that world, and could show over another entity in the next.
/// </summary>
[TestFixture]
[TestOf(typeof(ChatUIController))]
public sealed class KsReconnectDropsSpeechBubblesTest : GameTest
{
    public override PoolSettings PoolSettings => new()
    {
        Dirty = true,
        Connected = true,
        DummyTicker = false,
        InLobby = false,
    };

    [Test]
    public async Task DisconnectingDropsShownBubbles()
    {
        await Client.WaitAssertion(() =>
        {
            var userInterfaceManager = Client.Resolve<IUserInterfaceManager>();
            var chatController = userInterfaceManager.GetUIController<ChatUIController>();
            var speakerUid = Client.Session!.AttachedEntity!.Value;

            // An emote's bubble shows its text as it is, with no speaker markup needed.
            chatController.ProcessChatMessage(new ChatMessage(ChatChannel.Emotes, "waves", "waves",
                CEntMan.GetNetEntity(speakerUid), null));
        });

        List<SpeechBubble> bubbles = [];
        for (var i = 0; i < 30 && bubbles.Count == 0; i++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => bubbles = GetShownBubbles());
        }

        Assert.That(bubbles, Is.Not.Empty, "No speech bubble was shown, so there is nothing to drop.");

        await Pair.Disconnect();

        await Client.WaitAssertion(() =>
            Assert.That(bubbles.All(bubble => bubble.Disposed), Is.True,
                "A speech bubble of the previous connection was still there after disconnecting."));
    }

    private List<SpeechBubble> GetShownBubbles()
    {
        // Read from the controller, since a headless client's screen need not have the bubbles' container in it.
        var chatController = Client.Resolve<IUserInterfaceManager>().GetUIController<ChatUIController>();
        var activeBubbles = (Dictionary<EntityUid, List<SpeechBubble>>)typeof(ChatUIController)
            .GetField("_activeSpeechBubbles", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(chatController)!;
        return activeBubbles.Values.SelectMany(bubbles => bubbles).ToList();
    }
}
