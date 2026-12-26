using Content.Shared.Chat;
using Robust.Shared.Player;

namespace Content.Server.Chat.Systems;

public sealed partial class ChatSystem
{
    /// <summary>
    ///     The players shown the words of a whisper from <paramref name="sourceUid"/>, not a muffled version: those near
    ///         it, in person or through a camera, AI eye or vehicle, and observers at any distance on its map - of those
    ///         <paramref name="range"/> sends the whisper to at all.
    ///         Reading is not hearing: a vehicle's passengers are on another map, where a sound at the source is silent.
    /// </summary>
    /// <returns>Each player, and whether they are only reached as an observer.</returns>
    public IEnumerable<(ICommonSession Session, bool Observer)> KsGetClearWhisperListeners(EntityUid sourceUid, ChatTransmitRange range)
    {
        foreach (var (session, data) in GetRecipients(sourceUid, WhisperMuffledRange, ChatChannel.Whisper))
        {
            if ((data.Observer || data.Range <= WhisperClearRange) &&
                MessageRangeCheck(session, data, range) == MessageRangeCheckResult.Full)
                yield return (session, data.Observer);
        }
    }
}
