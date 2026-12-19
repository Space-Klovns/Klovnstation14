using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._KS14.Minigames.Admin;

[AdminCommand(AdminFlags.Round)]
public sealed class KsMinigameResetCooldownCommand : KsMinigameAdminCommand
{
    public override string Command => "ks_minigame_resetcooldown";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteError(Loc.GetString("cmd-ks-minigame-admin-wrong-args", ("help", Help)));
            return;
        }

        if (!PlayerManager.TryGetUserId(args[0], out var target))
        {
            shell.WriteError(Loc.GetString("cmd-ks-minigame-admin-no-player", ("name", args[0])));
            return;
        }

        var cleared = Lobbies.ResetCreateCooldowns(target);
        var name = NameOf(target);
        Finish(shell, null, $"cleared {cleared} creation cooldowns of {name}");
        shell.WriteLine(Loc.GetString("cmd-ks_minigame_resetcooldown-done", ("name", name), ("count", cleared)));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length == 1
            ? CompletionResult.FromHintOptions(CompletionHelper.SessionNames(players: PlayerManager), Loc.GetString("cmd-ks-minigame-admin-player-hint"))
            : CompletionResult.Empty;
    }
}
