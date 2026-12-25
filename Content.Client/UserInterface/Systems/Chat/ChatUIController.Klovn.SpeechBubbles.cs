using System.Linq;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface.Controllers;

namespace Content.Client.UserInterface.Systems.Chat;

public sealed partial class ChatUIController : IOnSystemUnloaded<TransformSystem>
{
    /// <summary>
    ///     Removes every speech bubble along with the entities that spoke them. A bubble holds its connection's transform
    ///     system, and one whose speaker is gone gets hidden: hidden controls get no frame updates, so it would never time
    ///     out, and would keep that connection's whole entity world alive for as long as the client runs.
    /// </summary>
    public void OnSystemUnloaded(TransformSystem system)
    {
        _queuedSpeechBubbles.Clear();

        foreach (var (senderUid, bubbles) in _activeSpeechBubbles.ToArray())
        {
            foreach (var bubble in bubbles.ToArray())
                RemoveSpeechBubble(senderUid, bubble);
        }
    }
}
