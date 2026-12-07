using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._KS14.Procedural.Editor;

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsProcgenThemeSourcesCommand : LocalizedEntityCommands
{
    [Dependency] private KsProcgenThemeLibrarySystem _library = default!;
    public override string Command => "ksprocgen_theme_sources";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length is < 1 or > 2 || args[0].Length > 64 ||
            args.Length == 2 && args[1] is not ("content" or "utility"))
        { shell.WriteError(Loc.GetString("cmd-ksprocgen_theme_sources-help")); return; }
        if (!_library.TryInspectSources(args[0], out var inspection, out var issue))
        { shell.WriteError(Loc.GetString("cmd-ksprocgen_theme_sources-failed", ("reason", issue!.Code))); return; }
        shell.WriteLine(Loc.GetString("cmd-ksprocgen_theme_sources-status", ("schema", inspection!.SchemaVersion),
            ("document", inspection.DocumentId.ToString("N")), ("revision", inspection.Revision),
            ("content", inspection.Content.Issue?.Code ?? "Captured"), ("utility", inspection.Utilities.Issue?.Code ?? "Captured"),
            ("validation", inspection.AuthoringIssue?.Code ?? "Validated")));
        if (args.Length == 1) return;
        var selected = args[1] == "content" ? inspection.Content : inspection.Utilities;
        if (selected.Text != null) shell.WriteLine(selected.Text);
        else shell.WriteError(Loc.GetString("cmd-ksprocgen_theme_sources-failed", ("reason", selected.Issue!.Code)));
    }
}
