using System.Globalization;
using System.Linq;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Server.Player;
using Robust.Shared.Console;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Voice.Commands;

/// <summary>
///     <c>vcmute &lt;player&gt; [minutes, 0 = rest of round] [reason...]</c>
/// </summary>
[AdminCommand(AdminFlags.Moderator)]
public sealed partial class KsVoiceMuteCommand : LocalizedEntityCommands
{
    /// <summary>
    ///     Longest timed mute, in minutes (a year). Anything longer is what round mutes and bans are for.
    /// </summary>
    private const float MaxMinutes = 525600f;

    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private KsVoiceSystem _voiceSystem = default!;

    public override string Command => "vcmute";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 1)
        {
            shell.WriteError(Loc.GetString("cmd-vcmute-invalid-args"));
            return;
        }

        if (!_playerManager.TryGetSessionByUsername(args[0], out var targetSession))
        {
            shell.WriteError(Loc.GetString("cmd-vcmute-no-player", ("player", args[0])));
            return;
        }

        TimeSpan? duration = null;
        if (args.Length >= 2)
        {
            if (!float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var minutes) ||
                !float.IsFinite(minutes) ||
                minutes < 0f ||
                minutes > MaxMinutes)
            {
                shell.WriteError(Loc.GetString("cmd-vcmute-invalid-minutes"));
                return;
            }

            if (minutes > 0f)
                duration = TimeSpan.FromMinutes((double)minutes);
        }

        var reason = args.Length >= 3
            ? string.Join(' ', args.Skip(2))
            : Loc.GetString("ks-voice-mute-reason-none");

        _voiceSystem.Mute(targetSession.UserId, duration, reason, shell.Player);
        shell.WriteLine(Loc.GetString("cmd-vcmute-success", ("player", targetSession.Name)));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length switch
        {
            1 => CompletionResult.FromHintOptions(CompletionHelper.SessionNames(players: _playerManager), Loc.GetString("cmd-vcmute-player-completion")),
            2 => CompletionResult.FromHint(Loc.GetString("cmd-vcmute-minutes-completion")),
            _ => CompletionResult.FromHint(Loc.GetString("cmd-vcmute-reason-completion")),
        };
    }
}

/// <summary>
///     <c>vcunmute &lt;player or user id&gt;</c>. A mute outlasts its player's connection, so this takes any player the
///         server has seen since it started, not only those online.
/// </summary>
[AdminCommand(AdminFlags.Moderator)]
public sealed partial class KsVoiceUnmuteCommand : LocalizedEntityCommands
{
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private KsVoiceSystem _voiceSystem = default!;

    public override string Command => "vcunmute";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteError(Loc.GetString("cmd-vcunmute-invalid-args"));
            return;
        }

        if (!TryGetUserId(args[0], out var targetUserId))
        {
            shell.WriteError(Loc.GetString("cmd-vcunmute-no-player", ("player", args[0])));
            return;
        }

        var targetName = _voiceSystem.GetPlayerName(targetUserId);
        shell.WriteLine(_voiceSystem.Unmute(targetUserId, shell.Player)
            ? Loc.GetString("cmd-vcunmute-success", ("player", targetName))
            : Loc.GetString("cmd-vcunmute-not-muted", ("player", targetName)));
    }

    private bool TryGetUserId(string nameOrUserId, out NetUserId userId)
    {
        if (_playerManager.TryGetUserId(nameOrUserId, out userId))
            return true;

        if (!Guid.TryParse(nameOrUserId, out var guid))
            return false;

        userId = new NetUserId(guid);
        return true;
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        if (args.Length != 1)
            return CompletionResult.Empty;

        var mutedNames = _playerManager.GetAllPlayerData()
            .Where(data => _voiceSystem.IsMuted(data.UserId))
            .Select(data => _playerManager.TryGetUserId(data.UserName, out var namedUserId) && namedUserId == data.UserId
                ? new CompletionOption(data.UserName)
                : new CompletionOption(data.UserId.ToString(), data.UserName));
        return CompletionResult.FromHintOptions(mutedNames, Loc.GetString("cmd-vcunmute-player-completion"));
    }
}

/// <summary>
///     <c>vcmutes</c>: lists active voice mutes.
/// </summary>
[AdminCommand(AdminFlags.Moderator)]
public sealed partial class KsVoiceMuteListCommand : LocalizedEntityCommands
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsVoiceSystem _voiceSystem = default!;

    private readonly List<(NetUserId UserId, TimeSpan Remaining)> _autoMutes = [];

    public override string Command => "vcmutes";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        _voiceSystem.GetAutoMutes(_autoMutes);
        if (_voiceSystem.Mutes.Count == 0 && _autoMutes.Count == 0)
        {
            shell.WriteLine(Loc.GetString("cmd-vcmutes-none"));
            return;
        }

        foreach (var (userId, mute) in _voiceSystem.Mutes)
        {
            var length = mute.Until == null
                ? Loc.GetString("ks-voice-mute-length-round")
                : Loc.GetString("ks-voice-mute-length-minutes",
                    ("minutes", (int)Math.Ceiling(Math.Max(0d, (mute.Until.Value - _gameTiming.RealTime).TotalMinutes))));

            shell.WriteLine(Loc.GetString("cmd-vcmutes-entry",
                ("player", _voiceSystem.GetPlayerName(userId)),
                ("length", length),
                ("admin", mute.AdminName),
                ("reason", mute.Reason)));
        }

        foreach (var (userId, remaining) in _autoMutes)
        {
            shell.WriteLine(Loc.GetString("cmd-vcmutes-entry-auto",
                ("player", _voiceSystem.GetPlayerName(userId)),
                ("seconds", (int)Math.Ceiling(remaining.TotalSeconds))));
        }
    }
}
