using Content.Server.Administration.Logs;
using Content.Shared._KS14.Announcements;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Database;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;

namespace Content.Server._KS14.Announcements;

/// <summary>
///     Station-form announcements that follow each reader's language: a "<c>sender</c> Announcement:" header and the
///         line, with a sound. The server sends the keys and their arguments (<see cref="KsAnnouncementEvent"/>), never
///         text; each client formats them and puts them in its chat as upstream's announcements appear.
/// </summary>
public sealed partial class KsAnnouncementSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private IAdminLogManager _adminLogManager = default!;

    /// <summary>
    ///     Upstream's announcement volume.
    /// </summary>
    private static readonly AudioParams AnnouncementAudioParams = AudioParams.Default.WithVolume(-2f);

    /// <summary>
    ///     To every player whose entity, a ghost included, is on <paramref name="mapUid"/>'s map, and nobody else.
    /// </summary>
    /// <param name="volume">In decibels. Null: upstream's announcement volume.</param>
    public void AnnounceOnMap(EntityUid mapUid, LocId sender, KsPopupMessage message, SoundSpecifier? sound, Color? color = null, float? volume = null)
    {
        Announce(Filter.BroadcastMap(Transform(mapUid).MapID), sender, message, sound, color, volume);
    }

    public void Announce(Filter filter, LocId sender, KsPopupMessage message, SoundSpecifier? sound, Color? color = null, float? volume = null)
    {
        Send(filter, KsPopupMessage.Create(sender).ToPayload(EntityManager), message, sound, color, volume);

        // The log is read in the server's language.
        _adminLogManager.Add(LogType.Chat, LogImpact.Low, $"Announcement from {Loc.GetString(sender)}: {message.Format(EntityManager)}");
    }

    /// <summary>
    ///     A plain line in each player's chat: no "Announcement:" header and no sender, in the line's own colour.
    /// </summary>
    public void AnnounceLine(Filter filter, KsPopupMessage message, SoundSpecifier? sound, Color? color = null, float? volume = null)
    {
        Send(filter, null, message, sound, color, volume);
        _adminLogManager.Add(LogType.Chat, LogImpact.Low, $"Announcement line: {message.Format(EntityManager)}");
    }

    private void Send(Filter filter, KsPopupPayload? sender, KsPopupMessage message, SoundSpecifier? sound, Color? color, float? volume)
    {
        RaiseNetworkEvent(new KsAnnouncementEvent(sender, message.ToPayload(EntityManager), color), filter);

        if (sound != null)
            _audioSystem.PlayGlobal(sound, filter, recordReplay: true, volume is { } volumeDecibels ? AnnouncementAudioParams.WithVolume(volumeDecibels) : AnnouncementAudioParams);
    }
}
