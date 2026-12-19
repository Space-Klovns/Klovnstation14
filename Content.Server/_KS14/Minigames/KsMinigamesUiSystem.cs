using Content.Server.Administration.Managers;
using Content.Server.EUI;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Eui;
using Robust.Shared.Player;

namespace Content.Server._KS14.Minigames;

/// <summary>Keeps one minigames window open per viewer and tells it when a lobby changed.</summary>
public sealed partial class KsMinigamesUiSystem : EntitySystem
{
    [Dependency] private EuiManager _euiManager = default!;
    [Dependency] private KsMinigameLobbySystem _lobbies = default!;
    [Dependency] private KsMinigameOptionsSystem _options = default!;
    [Dependency] private IAdminManager _adminManager = default!;
    [Dependency] private ISharedPlayerManager _playerManager = default!;

    private readonly Dictionary<ICommonSession, KsMinigamesEui> _openEuis = new();

    [SubscribeNetworkEvent]
    private void OnOpenRequest(KsMinigamesOpenRequestEvent args, EntitySessionEventArgs session)
    {
        OpenEui(session.SenderSession);
    }

    public void OpenEui(ICommonSession session)
    {
        if (_openEuis.ContainsKey(session) || _lobbies.CanUse(session) != null)
            return;

        var eui = new KsMinigamesEui(this, EntityManager);
        _openEuis.Add(session, eui);
        _euiManager.OpenEui(eui, session);
    }

    /// <summary>Does what a window asked for. Returns why it was refused, or null.</summary>
    public KsPopupMessage? HandleMessage(ICommonSession session, EuiMessageBase message)
    {
        return message switch
        {
            KsMinigamesCreateMessage create => _lobbies.Create(session, create.Type, out _),
            KsMinigamesJoinMessage join => _lobbies.Join(session, join.LobbyId),
            KsMinigamesLeaveMessage => _lobbies.Leave(session),
            KsMinigamesSetLockedMessage locked => _lobbies.SetLocked(session, locked.Locked),
            KsMinigamesKickMessage kick => _lobbies.Kick(session, kick.User),
            KsMinigamesTransferHostMessage transfer => _lobbies.TransferHost(session, transfer.User),
            KsMinigamesStartMessage => _lobbies.Start(session),
            KsMinigamesSetReadyMessage ready => _lobbies.SetReady(session, ready.Ready),
            KsMinigamesSetSettingMessage setting => _lobbies.SetSetting(session, setting.OptionId, setting.Value),
            KsMinigamesSetChoiceMessage choice => _lobbies.SetChoice(session, choice.OptionId, choice.Value),
            KsMinigamesSetModifierMessage modifier => _lobbies.SetModifier(session, modifier.Modifier, modifier.Selected, modifier.Value),
            KsMinigamesAdminCloseMessage close => _lobbies.AdminClose(session, close.LobbyId),
            _ => null,
        };
    }

    public void OnEuiClosed(ICommonSession session)
    {
        _openEuis.Remove(session);
    }

    [SubscribeLocalEvent]
    private void OnLobbiesChanged(ref KsMinigameLobbiesChangedEvent args)
    {
        foreach (var eui in _openEuis.Values)
        {
            eui.StateDirty();
        }
    }
}
