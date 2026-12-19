using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._KS14.Minigames.Admin;

[AdminCommand(AdminFlags.Round)]
public sealed class KsMinigameKickCommand : KsMinigameAdminCommand
{
    public override string Command => "ks_minigame_kick";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (!TryGetLobbyId(shell, args, 2, out var lobbyId))
            return;

        if (!TryGetMember(lobbyId, args[1], out var target))
        {
            shell.WriteError(Loc.GetString("cmd-ks-minigame-admin-no-player", ("name", args[1])));
            return;
        }

        var name = NameOf(target);
        if (Finish(shell, Lobbies.ForceKick(lobbyId, target), $"removed {name} from lobby {lobbyId}"))
            shell.WriteLine(Loc.GetString("cmd-ks_minigame_kick-done", ("name", name), ("id", lobbyId)));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length switch
        {
            1 => LobbyCompletion(Loc.GetString("cmd-ks-minigame-admin-lobby-hint")),
            2 => CompletionResult.FromHintOptions(MemberNames(args[0]), Loc.GetString("cmd-ks-minigame-admin-player-hint")),
            _ => CompletionResult.Empty,
        };
    }
}
