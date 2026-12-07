using System.Linq;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._KS14.Procedural.Editor;

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsProcgenProjectSourceCheckCommand : LocalizedEntityCommands
{
    [Dependency] private KsProcgenProjectGenerationSystem _projects = default!;
    public override string Command => "ksprocgen_project_check_sources";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 2 || args[0].Length != 32 || args[1].Length is < 1 or > 128)
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_project_check_sources-help"));
            return;
        }
        if (!_projects.TryCheckStoredSources(args[0], args[1], out var result, out var issue))
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_project_check_sources-failed", ("reason", issue!.Code)));
            return;
        }
        shell.WriteLine(Loc.GetString("cmd-ksprocgen_project_check_sources-result", ("document", result!.DocumentId),
            ("revision", result.Revision), ("area", args[1]), ("rooms", result.Rooms), ("constants", result.ConstantRooms),
            ("members", result.Members),
            ("terrain", result.TerrainCells), ("residual", result.ResidualCells)));
        shell.WriteLine(Loc.GetString("cmd-ksprocgen_project_check_sources-probes", ("orientations", result.OrientationProbes),
            ("members", result.MemberProbes), ("rejected", result.RejectedOrientations.Count)));
        foreach (var rejection in result.RejectedOrientations.Take(8))
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_project_check_sources-rejection", ("room", rejection.RoomAssetId),
                ("orientation", rejection.Orientation.ToString()), ("reason", rejection.Reason)));
    }
}
