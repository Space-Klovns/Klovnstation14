using System.Linq;
using Content.Server.Administration.Logs;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Database;
using Robust.Shared.Console;
using Robust.Server.Player;

namespace Content.Server._KS14.Minigames.Admin;

/// <summary>What the minigame admin commands share: the lobby argument, the log line and the refusal output.</summary>
public abstract partial class KsMinigameAdminCommand : LocalizedEntityCommands
{
    [Dependency] protected IAdminLogManager AdminLogger = default!;
    [Dependency] protected IPlayerManager PlayerManager = default!;
    [Dependency] protected KsMinigameLobbySystem Lobbies = default!;

    protected bool TryGetLobbyId(IConsoleShell shell, string[] args, int expectedArgs, out int lobbyId)
    {
        lobbyId = 0;
        if (args.Length != expectedArgs)
        {
            shell.WriteError(Loc.GetString("cmd-ks-minigame-admin-wrong-args", ("help", Help)));
            return false;
        }

        if (int.TryParse(args[0], out lobbyId))
            return true;

        shell.WriteError(Loc.GetString("cmd-ks-minigame-admin-bad-lobby", ("value", args[0])));
        return false;
    }

    /// <summary>Writes the refusal as an error, or logs the action and returns true.</summary>
    protected bool Finish(IConsoleShell shell, KsPopupMessage? refusal, string logged)
    {
        if (refusal is { } message)
        {
            shell.WriteError(message.Format(EntityManager));
            return false;
        }

        AdminLogger.Add(LogType.AdminCommands, LogImpact.Medium,
            $"{(shell.Player != null ? shell.Player.Name : "The server console")} ran {Command}: {logged}");
        return true;
    }

    protected CompletionResult LobbyCompletion(string hint)
    {
        return CompletionResult.FromHintOptions(
            Lobbies.GetLobbies().Select(lobby => new CompletionOption($"{lobby.Comp.Id}", lobby.Comp.Minigame.Id)),
            hint);
    }
}
