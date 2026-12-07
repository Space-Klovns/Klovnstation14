using System.Linq;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._KS14.Procedural.Editor;

/// <summary>Read-only power forecasts for retained scenes, using the same backend available to editor hosts.</summary>
[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsProcgenPowerCommand : LocalizedEntityCommands
{
    [Dependency] private KsProcgenStageOwnershipSystem _ownership = default!;
    [Dependency] private KsProcgenStagePowerScenarioSystem _scenarios = default!;
    public override string Command => "ksprocgen_power";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 4 || !EntityUid.TryParse(args[0], out var rootUid) || !rootUid.IsValid() ||
            args[1] is not ("initial" or "current") || args[2] is not ("nominal" or "peak") ||
            args[3] is not ("constant" or "local"))
        { shell.WriteError(Loc.GetString("cmd-ksprocgen_power-help")); return; }
        var stage = _ownership.Snapshot().SingleOrDefault(candidate => candidate.MapUid == rootUid);
        if (stage == null)
        { shell.WriteError(Loc.GetString("cmd-ksprocgen_power-owner-missing")); return; }
        var kind = args[2] == "nominal" ? KsProcgenPowerLoadScenarioKind.Nominal : KsProcgenPowerLoadScenarioKind.DeclaredPeak;
        var options = new KsProcgenPowerScenarioOptions
        {
            ModelLocalSolidFuel = args[3] == "local", ModelLocalChemicalFuel = args[3] == "local",
        };
        var result = args[1] == "current" ? _scenarios.EvaluateCurrent(stage, kind, options: options)
            : _scenarios.EvaluateInitial(stage, kind, options: options);
        shell.WriteLine(Loc.GetString("cmd-ksprocgen_power-result", ("input", result.InputKind.ToString()),
            ("kind", result.Kind.ToString()), ("status", result.Status.ToString()), ("reason", result.IssueCode ?? "-"),
            ("work", result.Work), ("limit", result.WorkLimit), ("inspection", result.InspectionWork)));
        shell.WriteLine(Loc.GetString("cmd-ksprocgen_power-assumptions", ("fuel", args[3]),
            ("step", result.StepSeconds), ("startup", result.StartupTicks), ("observation", result.ObservationTicks)));
        WriteObservation(shell, result.InitialCharge, "cmd-ksprocgen_power-captured-charge");
        WriteObservation(shell, result.EmptyStart, "cmd-ksprocgen_power-empty-charge");
    }

    private void WriteObservation(IConsoleShell shell, KsProcgenPowerScenarioObservation? observation, string label)
    {
        if (observation == null) return;
        shell.WriteLine(Loc.GetString("cmd-ksprocgen_power-delivery", ("case", Loc.GetString(label)),
            ("loads", observation.Deliveries.Count), ("unmet", observation.Deliveries.Count(delivery => !delivery.Satisfied)),
            ("starting", observation.StartingBatteryJoules), ("ending", observation.EndingBatteryJoules)));
    }
}
