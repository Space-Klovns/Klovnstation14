using System.Globalization;
using Content.Server.Administration;
using Content.Shared.Administration;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Console;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural.Editor;

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsProcgenGenerateCommand : LocalizedEntityCommands
{
    [Dependency] private KsProcgenSavedThemeGenerationSystem _generation = default!;
    public override string Command => "ksprocgen_generate";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 4 || args[0].Length > 64 ||
            !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var width) || width is < 1 or > 64 ||
            !int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var height) || height is < 1 or > 64 ||
            !int.TryParse(args[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var seed))
        { shell.WriteError(Loc.GetString("cmd-ksprocgen_generate-invalid")); return; }
        var request = new KsProcgenRequest
        {
            RequestId = "SavedThemeRoom", Seed = seed, Mode = KsProcgenMode.Procedural,
            ConnectivityPolicy = KsProcgenConnectivityPolicy.PerIsland,
            Shape = new() { AddRectangles = new() { new() { Min = Vector2i.Zero, Max = new(width, height) } } },
        };
        var result = _generation.Generate(args[0], request);
        if (!result.Initialized)
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_generate-failed", ("reason", result.Generation.Issue?.Code ?? result.Generation.Status.ToString())));
            var recoveryIssue = result.CleanupIssue?.Code ?? result.Generation.PendingCleanup?.IssueCode;
            if (recoveryIssue != null)
                shell.WriteError(Loc.GetString("cmd-ksprocgen_scene-cleanup-failed", ("reason", recoveryIssue)));
            return;
        }
        var stage = result.Generation.Stage!;
        shell.WriteLine(Loc.GetString("cmd-ksprocgen_generate-created", ("map", (int) stage.MapId), ("root", stage.MapUid.ToString()),
            ("grid", EntityManager.GetNetEntity(stage.GridUid).ToString())));
    }
}
