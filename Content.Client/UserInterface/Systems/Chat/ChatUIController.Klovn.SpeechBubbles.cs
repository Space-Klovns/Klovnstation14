using System.Linq;
using Content.Client.Chat.UI;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface.Controllers;

namespace Content.Client.UserInterface.Systems.Chat;

public sealed partial class ChatUIController : IOnSystemUnloaded<TransformSystem>
{
    private readonly List<(EntityUid SpeakerUid, SpeechBubble Bubble)> _ksFinishedSpeechBubbles = [];

    /// <summary>
    ///     Removes the speech bubbles whose time is up or whose speaker is gone. A bubble does so itself, but only while it
    ///     is shown: one hidden behind a wall, or because its speaker was deleted, gets no frame updates.
    /// </summary>
    private void KsRemoveFinishedSpeechBubbles()
    {
        foreach (var (speakerUid, bubbles) in _activeSpeechBubbles)
        {
            var speakerDeleted = EntityManager.Deleted(speakerUid);
            foreach (var bubble in bubbles)
            {
                if (speakerDeleted || bubble.KsTimeIsUp)
                    _ksFinishedSpeechBubbles.Add((speakerUid, bubble));
            }
        }

        foreach (var (speakerUid, bubble) in _ksFinishedSpeechBubbles)
            RemoveSpeechBubble(speakerUid, bubble);

        _ksFinishedSpeechBubbles.Clear();
    }

    /// <summary>
    ///     Removes every speech bubble along with the entities that spoke them. A bubble holds its connection's transform
    ///     system, so one still up would keep that connection's whole entity world alive.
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
