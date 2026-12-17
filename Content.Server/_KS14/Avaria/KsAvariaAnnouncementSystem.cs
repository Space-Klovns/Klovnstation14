using Content.Server.Administration.Logs;
using Content.Shared._KS14.Avaria;
using Content.Shared.Database;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;

namespace Content.Server._KS14.Avaria;

public sealed partial class KsAvariaAnnouncementSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private IAdminLogManager _adminLog = default!;
    private static readonly SoundSpecifier Attention = new SoundPathSpecifier("/Audio/Announcements/attention.ogg");

    public void Announce(string message, Filter recipients)
    {
        RaiseNetworkEvent(new KsAvariaAnnouncementEvent(message), recipients);
        _audio.PlayGlobal(Attention, recipients, true);
        _adminLog.Add(LogType.Chat, LogImpact.Low, $"Avaria announcement: {Loc.GetString(message)}");
    }
}
