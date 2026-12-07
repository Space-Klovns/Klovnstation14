using System.Globalization;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._KS14.Procedural.Editor;

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsProcgenLivePowerCommand : LocalizedEntityCommands
{
    [Dependency] private KsProcgenLivePowerSystem _watches = default!;

    public override string Command => "ksprocgen_power_watch";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args is ["cancel"])
        {
            shell.WriteLine(Loc.GetString(_watches.Cancel(shell.Player)
                ? "cmd-ksprocgen_power_watch-cancelled"
                : "cmd-ksprocgen_power_watch-no-job"));
            return;
        }
        EntityUid? source = null;
        if (args is ["--source", var sourceId, ..])
        {
            if (!ResolveEntity(sourceId, out var sourceUid))
            {
                shell.WriteError(Loc.GetString("cmd-ksprocgen_power_watch-help"));
                return;
            }
            source = sourceUid;
            args = args[2..];
        }

        if (args.Length is < 6 or > (3 + 3 * KsProcgenLivePowerSystem.MaximumTargets) || args.Length % 3 != 0 ||
            !ResolveEntity(args[0], out var grid) ||
            !int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var startupTicks) ||
            !int.TryParse(args[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sampleTicks))
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_power_watch-help"));
            return;
        }

        var targets = new List<KsProcgenLivePowerTarget>();
        for (var i = 3; i < args.Length; i += 3)
        {
            if (!ResolveEntity(args[i], out var receiver) || !ResolveEntity(args[i + 1], out var provider) ||
                !float.TryParse(args[i + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out var requiredWatts))
            {
                shell.WriteError(Loc.GetString("cmd-ksprocgen_power_watch-help"));
                return;
            }
            targets.Add(new(receiver, provider, requiredWatts, source));
        }

        if (!_watches.TryStart(shell.Player, grid, targets, startupTicks, sampleTicks, Report, out var issue))
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_power_watch-issue", ("issue", issue ?? "-")));
            return;
        }
        shell.WriteLine(Loc.GetString("cmd-ksprocgen_power_watch-queued", ("targets", targets.Count), ("samples", sampleTicks)));

        void Report(KsProcgenLivePowerResult result)
        {
            var status = Loc.GetString(result.IssueCode != null ? "cmd-ksprocgen_power_watch-incomplete"
                : result.AllLoadsMet ? "cmd-ksprocgen_power_watch-met" : "cmd-ksprocgen_power_watch-unmet");
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_power_watch-result", ("status", status),
                ("samples", result.Samples), ("first", result.FirstSample?.ToString() ?? "-"),
                ("last", result.LastSample?.ToString() ?? "-"), ("issue", result.IssueCode ?? "-")));
            for (var i = 0; i < result.Deliveries.Count; i++)
            {
                var delivery = result.Deliveries[i];
                shell.WriteLine(Loc.GetString("cmd-ksprocgen_power_watch-delivery", ("receiver", args[3 + i * 3]),
                    ("required", delivery.Target.MinimumWatts), ("lowest", delivery.LowestWatts?.ToString("G4",
                        CultureInfo.InvariantCulture) ?? "-"), ("unmet", delivery.UnmetSamples)));
                if (delivery.SourceWindow is { } window)
                {
                    var support = Loc.GetString(result.IssueCode != null ? "cmd-ksprocgen_power_watch-source-incomplete"
                        : window.SourceSustained ? "cmd-ksprocgen_power_watch-source-sustained"
                        : "cmd-ksprocgen_power_watch-source-unverified");
                    shell.WriteLine(Loc.GetString("cmd-ksprocgen_power_watch-source-result", ("status", support),
                        ("source", window.SourceJoules), ("mv", window.SubstationFlowJoules), ("lv", window.ApcFlowJoules),
                        ("substation-charge", window.SubstationChargeChange), ("apc-charge", window.ApcChargeChange)));
                }
            }
        }
    }

    private bool ResolveEntity(string input, out EntityUid uid)
    {
        uid = default;
        if (!NetEntity.TryParse(input, out var network) || !EntityManager.TryGetEntity(network, out var entity) || entity == null)
            return false;

        uid = entity.Value;
        return true;
    }
}
