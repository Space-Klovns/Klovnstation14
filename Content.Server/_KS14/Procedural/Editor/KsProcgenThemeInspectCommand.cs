using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._KS14.Procedural.Editor;

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsProcgenThemeInspectCommand : LocalizedEntityCommands
{
    [Dependency] private KsProcgenThemeSourceWorkspaceSystem _sources = default!;
    public override string Command => "ksprocgen_theme_inspect";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player == null || args.Length != 1)
        { shell.WriteError(Loc.GetString("cmd-ksprocgen_theme_inspect-help")); return; }
        if (!_sources.Open(shell.Player, args[0], out var issue))
            shell.WriteError(Loc.GetString("cmd-ksprocgen_theme_sources-failed", ("reason", issue!.Code)));
    }
}
