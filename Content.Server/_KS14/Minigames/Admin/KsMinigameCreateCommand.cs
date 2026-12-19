using Content.Server.Administration;
using Content.Shared._KS14.Minigames;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._KS14.Minigames.Admin;

[AdminCommand(AdminFlags.Round)]
public sealed class KsMinigameCreateCommand : KsMinigameAdminCommand
{
    public override string Command => "ks_minigame_create";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player)
        {
            shell.WriteError(Loc.GetString("cmd-ks-minigame-admin-player-only"));
            return;
        }

        if (args.Length != 1)
        {
            shell.WriteError(Loc.GetString("cmd-ks-minigame-admin-wrong-args", ("help", Help)));
            return;
        }

        if (!Finish(shell, Lobbies.ForceCreate(player, args[0], out var lobby), $"created a {args[0]} lobby"))
            return;

        shell.WriteLine(Loc.GetString("cmd-ks_minigame_create-done", ("id", lobby.Comp.Id)));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length == 1
            ? CompletionResult.FromHintOptions(CompletionHelper.PrototypeIDs<KsMinigamePrototype>(), Loc.GetString("cmd-ks_minigame_create-hint"))
            : CompletionResult.Empty;
    }
}
