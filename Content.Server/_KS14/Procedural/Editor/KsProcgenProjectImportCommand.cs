using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._KS14.Procedural.Editor;

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsProcgenProjectImportCommand : LocalizedEntityCommands
{
    [Dependency] private KsProcgenProjectLibrarySystem _projects = default!;
    public override string Command => "ksprocgen_project_import";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_project_import-help"));
            return;
        }
        if (!_projects.TryImportProjectFile(args[0], out var project, out var key, out var issue))
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_project_import-failed", ("reason", issue!.Code)));
            return;
        }
        shell.WriteLine(Loc.GetString("cmd-ksprocgen_project_import-saved", ("key", key!),
            ("document", project!.DocumentId), ("revision", project.Revision)));
    }
}
