using System.Globalization;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._KS14.Procedural.Editor;

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsProcgenProjectGenerateCommand : LocalizedEntityCommands
{
    [Dependency] private KsProcgenProjectGenerationSystem _projects = default!;
    public override string Command => "ksprocgen_project_generate";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 3 || args[0].Length != 32 || args[1].Length is < 1 or > 128 ||
            !int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var revision))
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_project_generate-help"));
            return;
        }
        var result = _projects.GenerateStored(args[0], args[1], revision);
        if (result.Status == KsProcgenProjectGenerationStatus.Initialized)
        {
            foreach (var area in result.Stages)
                shell.WriteLine(Loc.GetString("cmd-ksprocgen_project_generate-area", ("area", area.AreaId),
                    ("root", area.Stage.MapUid.ToString()), ("map", (int) area.Stage.MapId)));
            return;
        }
        shell.WriteError(Loc.GetString("cmd-ksprocgen_project_generate-failed", ("area", result.FailedArea ?? "-"),
            ("reason", result.Issue?.Code ?? result.Status.ToString())));
        foreach (var failure in result.CleanupFailures)
            shell.WriteError(Loc.GetString("cmd-ksprocgen_project_generate-cleanup", ("area", failure.AreaId), ("reason", failure.Code)));
        foreach (var pending in result.PendingAllocations)
            shell.WriteError(Loc.GetString("cmd-ksprocgen_project_generate-cleanup", ("area", pending.AreaId),
                ("reason", pending.Recovery.IssueCode)));
    }
}
