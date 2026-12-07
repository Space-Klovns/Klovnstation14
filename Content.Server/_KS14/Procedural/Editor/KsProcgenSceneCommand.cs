using System.Linq;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._KS14.Procedural.Editor;

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsProcgenSceneCommand : LocalizedEntityCommands
{
    [Dependency] private KsProcgenSceneManagementSystem _scenes = default!;
    public override string Command => "ksprocgen_scene";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length == 1 && args[0] == "list")
        {
            var scenes = _scenes.Snapshot();
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_scene-count", ("count", scenes.Count)));
            foreach (var scene in scenes)
                shell.WriteLine(Loc.GetString("cmd-ksprocgen_scene-entry", ("root", scene.RootUid.ToString()), ("map", (int) scene.MapId),
                    ("kind", scene.Kind.ToString()), ("state", Loc.GetString(scene.Active ? scene.Initialized ? "cmd-ksprocgen_scene-active" : "cmd-ksprocgen_scene-uninitialized" : "cmd-ksprocgen_scene-pending"))));
            return;
        }
        if (args.Length == 1 && args[0] == "recover")
        {
            var count = _scenes.RecoverPending(out var issue);
            if (issue != null) shell.WriteError(Loc.GetString("cmd-ksprocgen_scene-cleanup-failed", ("reason", issue.Code)));
            else shell.WriteLine(Loc.GetString("cmd-ksprocgen_scene-recovered", ("count", count)));
            return;
        }
        if (args.Length == 2 && args[0] == "discard" && EntityUid.TryParse(args[1], out var rootUid) && rootUid.IsValid())
        {
            if (_scenes.Discard(rootUid, out var issue)) shell.WriteLine(Loc.GetString("cmd-ksprocgen_scene-discarded"));
            else shell.WriteError(Loc.GetString("cmd-ksprocgen_scene-cleanup-failed", ("reason", issue!.Code)));
            return;
        }
        if (args.Length == 3 && args[0] == "access" && EntityUid.TryParse(args[1], out var accessRoot) && accessRoot.IsValid() &&
            EntityUid.TryParse(args[2], out var actorUid) && actorUid.IsValid())
        {
            if (!_scenes.TryInspectAccess(accessRoot, actorUid, out var report, out var issue))
            {
                shell.WriteError(Loc.GetString("cmd-ksprocgen_scene-access-failed", ("reason", issue!.Code)));
                return;
            }
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_scene-access-result", ("status", report!.Status.ToString()),
                ("reason", report.Reason), ("observed", report.CardinalPaths.Count), ("conditional", report.ConditionalDoorPaths.Count),
                ("doors", report.Doors.Count), ("pairs", report.FixturePairs), ("probes", report.FloorProbes)));
            if (report.ConfigurationId is { } configuration)
                shell.WriteLine(Loc.GetString("cmd-ksprocgen_scene-access-configuration", ("configuration", configuration),
                    ("networks", report.ObservedNetworks), ("groups", report.FailedGroups.Count == 0 ? "-" : string.Join(", ", report.FailedGroups))));
            if (report.IsolationObserved)
                shell.WriteLine(Loc.GetString("cmd-ksprocgen_scene-access-isolated"));
            if (report.ForbiddenNetworkRoot is { } forbidden)
                shell.WriteLine(Loc.GetString("cmd-ksprocgen_scene-access-joined", ("x", forbidden.X), ("y", forbidden.Y)));
            foreach (var door in report.Doors.Take(12))
                shell.WriteLine(Loc.GetString("cmd-ksprocgen_scene-access-door", ("x", door.Cell.X), ("y", door.Cell.Y),
                    ("result", door.Result)));
            return;
        }
        shell.WriteError(Loc.GetString("cmd-ksprocgen_scene-invalid"));
    }
}
