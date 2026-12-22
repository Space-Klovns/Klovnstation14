using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._KS14.Minigames.Admin;

[AdminCommand(AdminFlags.Round)]
public sealed class KsMinigameCloseCommand : KsMinigameAdminCommand
{
    public override string Command => "ks_minigame_close";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (!TryGetLobbyId(shell, args, 1, out var lobbyId))
            return;

        if (Finish(shell, Lobbies.ForceClose(lobbyId), $"closed lobby {lobbyId}"))
            shell.WriteLine(Loc.GetString("cmd-ks_minigame_close-done", ("id", lobbyId)));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
        => args.Length == 1 ? LobbyCompletion(Loc.GetString("cmd-ks-minigame-admin-lobby-hint")) : CompletionResult.Empty;
}
