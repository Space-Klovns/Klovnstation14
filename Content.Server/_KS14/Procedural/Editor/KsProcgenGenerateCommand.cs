using System.Globalization;
using Content.Server.Administration;
using Content.Shared.Administration;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;
using Robust.Shared.Console;

namespace Content.Server._KS14.Procedural.Editor;

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsProcgenGenerateCommand : LocalizedEntityCommands
{
    [Dependency] private KsProcgenSavedThemeJobSystem _jobs = default!;
    public override string Command => "ksprocgen_generate";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length is not (4 or 5) || args.Length == 5 && args[4] != "hull" || args[0].Length > 64 ||
            !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var width) || width is < 1 or > 64 ||
            !int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var height) || height is < 1 or > 64 ||
            !int.TryParse(args[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var seed))
        { shell.WriteError(Loc.GetString("cmd-ksprocgen_generate-invalid")); return; }
        if (!KsProcgenThemeSceneShape.TryBuild(new() { Width = width, Height = height, EncloseShape = args.Length == 5 },
                out var shape, out var shapeIssue))
        { shell.WriteError(Loc.GetString("cmd-ksprocgen_generate-failed", ("reason", shapeIssue!.Code))); return; }
        var request = new KsProcgenRequest
        {
            RequestId = "SavedThemeRoom", Seed = seed, Mode = KsProcgenMode.Procedural,
            ConnectivityPolicy = KsProcgenConnectivityPolicy.PerIsland,
            Shape = shape!,
        };
        var owner = new object();
        KsProcgenSavedThemeJob? job = null;
        void Report()
        {
            if (job != null && _jobs.Take(owner, job, out var result))
                ReportResult(shell, result!);
        }
        if (!_jobs.TryStart(owner, (object?) shell.Player ?? shell, args[0], request, Report, out job, out var issue))
        { shell.WriteError(Loc.GetString("cmd-ksprocgen_generate-failed", ("reason", issue!.Code))); return; }
        shell.WriteLine(Loc.GetString("cmd-ksprocgen_generate-queued"));
    }

    private void ReportResult(IConsoleShell shell, KsProcgenSavedThemeGenerationResult result)
    {
        if (result.Atmosphere is { } gas)
            shell.WriteLine(Loc.GetString("ks-procgen-hosted-operating-gas", ("required", gas.RequiredTicks),
                ("ticks", gas.ObservedTicks), ("cycles", gas.Cycles),
                ("result", gas.IssueCode ?? Loc.GetString("ks-procgen-hosted-operating-gas-stable"))));
        if (result.SearchStatus.Length != 0)
        {
            shell.WriteLine(Loc.GetString("ks-procgen-theme-scene-attempts", ("count", result.Attempts.Count), ("status", result.SearchStatus)));
            foreach (var attempt in result.Attempts)
                shell.WriteLine(Loc.GetString("ks-procgen-theme-scene-attempt", ("number", attempt.Number),
                    ("candidate", attempt.CandidateOrdinal), ("phase", attempt.Phase), ("reason", attempt.IssueCode),
                    ("retired", attempt.RetirementVerified.ToString())));
        }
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
