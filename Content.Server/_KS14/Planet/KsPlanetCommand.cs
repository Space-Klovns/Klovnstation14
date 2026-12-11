using Content.Server.Administration;
using Content.Shared._KS14.Planet;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Planet;

/// <summary>
///     Makes planets and lists them: <c>ksplanet create &lt;prototype&gt; [seed]</c>, <c>ksplanet info</c>.
/// </summary>
[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsPlanetCommand : LocalizedEntityCommands
{
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private KsPlanetSystem _planets = default!;

    public override string Command => "ksplanet";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        switch (args.Length > 0 ? args[0] : string.Empty)
        {
            case "create":
                Create(shell, args);
                break;
            case "info":
                Info(shell);
                break;
            default:
                shell.WriteError(Loc.GetString("cmd-ksplanet-help"));
                break;
        }
    }

    private void Create(IConsoleShell shell, string[] args)
    {
        if (args.Length is < 2 or > 3)
        {
            shell.WriteError(Loc.GetString("cmd-ksplanet-help"));
            return;
        }

        if (!_prototypes.HasIndex<KsPlanetPrototype>(args[1]))
        {
            shell.WriteError(Loc.GetString("cmd-ksplanet-unknown", ("prototype", args[1])));
            return;
        }

        int? seed = null;

        if (args.Length == 3)
        {
            if (!int.TryParse(args[2], out var parsed))
            {
                shell.WriteError(Loc.GetString("cmd-ksplanet-bad-seed", ("value", args[2])));
                return;
            }

            seed = parsed;
        }

        var map = _planets.CreatePlanet(args[1], seed);
        shell.WriteLine(Loc.GetString("cmd-ksplanet-created",
            ("prototype", args[1]),
            ("map", EntityManager.GetComponent<TransformComponent>(map).MapID)));
    }

    private void Info(IConsoleShell shell)
    {
        var statuses = _planets.GetStatuses();
        var stats = _planets.Stats;

        shell.WriteLine(Loc.GetString("cmd-ksplanet-totals",
            ("planets", statuses.Count),
            ("active", stats.PlanetsActive),
            ("regions", stats.RegionsHeld),
            ("megabytes", (stats.RegionsHeld * KsPlanetRegion.Size * KsPlanetRegion.Size * 2 / (1024f * 1024f)).ToString("F1")),
            ("generated", stats.RegionsGenerated),
            ("streaming", (stats.StreamingMillisecondsTotal / Math.Max(1, stats.StreamingTicks)).ToString("F2"))));

        if (statuses.Count == 0)
        {
            shell.WriteLine(Loc.GetString("cmd-ksplanet-none"));
            return;
        }

        foreach (var status in statuses)
        {
            shell.WriteLine(Loc.GetString("cmd-ksplanet-status",
                ("map", EntityManager.GetComponent<TransformComponent>(status.Map).MapID),
                ("prototype", status.Prototype),
                ("width", status.Size.X),
                ("height", status.Size.Y),
                ("regions", status.Regions),
                ("chunks", status.LoadedChunks),
                ("paused", status.Paused ? "true" : "false")));
        }
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length switch
        {
            1 => CompletionResult.FromHintOptions(new[] { "create", "info" }, Loc.GetString("cmd-ksplanet-action-completion")),
            2 when args[0] == "create" => CompletionResult.FromHintOptions(
                CompletionHelper.PrototypeIDs<KsPlanetPrototype>(),
                Loc.GetString("cmd-ksplanet-prototype-completion")),
            3 when args[0] == "create" => CompletionResult.FromHint(Loc.GetString("cmd-ksplanet-seed-completion")),
            _ => CompletionResult.Empty,
        };
    }
}
