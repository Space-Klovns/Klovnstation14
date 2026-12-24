using System.Linq;
using Content.Client.Examine;
using Robust.Client.UserInterface.Controllers;

namespace Content.Client.UserInterface.Systems.Chat;

public sealed partial class ChatUIController : IOnSystemUnloaded<ExamineSystem>
{
    /// <summary>
    ///     Drops every speech bubble, shown or queued, along with the entity systems of the connection it belongs to.
    /// </summary>
    /// <remarks>
    ///     A bubble only dies while the game screen draws it, so one still up at a disconnect stayed: it held the old
    ///         connection's whole entity world, and could show again over an unrelated entity that was given the old one's
    ///         uid. <see cref="ExamineSystem"/> stands for all the systems here, being one the bubbles need anyway.
    /// </remarks>
    public void OnSystemUnloaded(ExamineSystem system)
    {
        _queuedSpeechBubbles.Clear();

        foreach (var (uid, bubbles) in _activeSpeechBubbles.ToArray())
        {
            foreach (var bubble in bubbles.ToArray())
            {
                RemoveSpeechBubble(uid, bubble);
            }
        }
    }
}
