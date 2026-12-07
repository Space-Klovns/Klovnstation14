using Content.Server.Administration;
using Content.Server.EUI;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._KS14.Procedural.Editor;

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsProcgenProjectEditCommand : LocalizedEntityCommands
{
    [Dependency] private EuiManager _euis = default!;
    public override string Command => "ksprocgen_project_edit";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player == null || args.Length != 1 || args[0].Length != 32)
        { shell.WriteError(Loc.GetString("ks-procgen-theme-project-command-error")); return; }
        if (!EntityManager.System<KsProcgenProjectLibrarySystem>().TryLoadEditor(args[0], out var seed, out var issue))
        { shell.WriteError(Loc.GetString("ks-procgen-theme-project-load-error", ("reason", issue?.Code ?? "ProjectLoadFailed"))); return; }
        _euis.OpenEui(new KsProcgenThemeEditorEui(seed!), shell.Player);
    }
}
