using Content.Server.Administration.Managers;
using Content.Server.GameTicking;
using Content.Shared._KS14.Administration.AdminMenu;
using Robust.Server.Player;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Administration.AdminMenu;

/// <summary>
///     Answers the F7 admin menu's requests. Nothing a client sends is trusted: every handler first checks that the sender is
///         an active admin (a de-adminned admin is not), then that they are not asking faster than the menu ever does.
/// </summary>
public sealed partial class KsAdminMenuSystem : EntitySystem
{
    [Dependency] private IAdminManager _adminManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private GameTicker _gameTicker = default!;

    /// <summary>
    ///     The least time between two requests of the same kind from one admin. The menu asks when a page is shown and on a
    ///         slow timer, so this is only ever met by a modified client.
    /// </summary>
    public static readonly TimeSpan PlayersMinGap = TimeSpan.FromSeconds(0.5);

    /// <summary>
    ///     When each admin may next be answered, keyed by user. Sessions are not entities, so this cannot be a component;
    ///         it is dropped when the session disconnects.
    /// </summary>
    private readonly Dictionary<NetUserId, TimeSpan> _nextPlayersAnswer = new();

    public override void Initialize()
    {
        base.Initialize();

        _playerManager.PlayerStatusChanged += OnPlayerStatusChanged;
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _playerManager.PlayerStatusChanged -= OnPlayerStatusChanged;
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus == SessionStatus.Disconnected)
            _nextPlayersAnswer.Remove(args.Session.UserId);
    }

    [SubscribeNetworkEvent]
    private void OnPlayersRequest(KsAdminMenuPlayersRequestEvent request, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        if (!IsMenuAdmin(session) || !TryBeginRequest(session, _nextPlayersAnswer, PlayersMinGap))
            return;

        RaiseNetworkEvent(new KsAdminMenuPlayersEvent(request.RequestId, BuildRoundInfo()), session.Channel);
    }

    /// <summary>
    ///     Whether the session is an active admin who may open the menu. A de-adminned admin is a player for this.
    /// </summary>
    private bool IsMenuAdmin(ICommonSession session)
    {
        return _adminManager.GetAdminData(session, includeDeAdmin: false)?.CanAdminMenu() == true;
    }

    private bool TryBeginRequest(ICommonSession session, Dictionary<NetUserId, TimeSpan> nextAnswer, TimeSpan minGap)
    {
        var now = _gameTiming.CurTime;
        if (nextAnswer.TryGetValue(session.UserId, out var allowedAt) && now < allowedAt)
            return false;

        nextAnswer[session.UserId] = now + minGap;
        return true;
    }

    private KsAdminMenuRoundInfo BuildRoundInfo()
    {
        var preset = _gameTicker.CurrentPreset ?? _gameTicker.Preset;
        var runLevel = _gameTicker.RunLevel switch
        {
            GameRunLevel.InRound => KsAdminMenuRunLevel.InRound,
            GameRunLevel.PostRound => KsAdminMenuRunLevel.PostRound,
            _ => KsAdminMenuRunLevel.Lobby,
        };

        return new KsAdminMenuRoundInfo(_gameTicker.RoundId, preset?.ID, preset?.ModeTitle, runLevel);
    }
}
