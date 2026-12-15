using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Piping.Shaping;

/// <summary>
///     Immediately and irreversibly replaces every <see cref="KsPipeShapeSpawnerComponent"/> marker on one grid with
///     the pipes it would become at map init, even on a map that was never initialised.
/// </summary>
[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsResolveAllPipeSpawnersOnGridCommand : LocalizedEntityCommands
{
    [Dependency] private KsPipeShapeSpawnerSystem _pipeShapeSpawnerSystem = default!;

    public override string Command => "ksresolveallpipespawnersongrid";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteError(Loc.GetString("cmd-ksresolveallpipespawnersongrid-invalid-args"));
            return;
        }

        if (!NetEntity.TryParse(args[0], out var netEntity) || !EntityManager.TryGetEntity(netEntity, out var gridUid))
        {
            shell.WriteError(Loc.GetString("cmd-ksresolveallpipespawnersongrid-bad-uid", ("value", args[0])));
            return;
        }

        if (!EntityManager.HasComponent<MapGridComponent>(gridUid))
        {
            shell.WriteError(Loc.GetString("cmd-ksresolveallpipespawnersongrid-not-a-grid", ("uid", args[0])));
            return;
        }

        var count = _pipeShapeSpawnerSystem.ResolveGrid(gridUid.Value);
        shell.WriteLine(Loc.GetString("cmd-ksresolveallpipespawnersongrid-success",
            ("count", count),
            ("grid", EntityManager.ToPrettyString(gridUid.Value))));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length == 1
            ? CompletionResult.FromHintOptions(
                CompletionHelper.Components<MapGridComponent>(args[0], EntityManager),
                Loc.GetString("cmd-ksresolveallpipespawnersongrid-grid-completion"))
            : CompletionResult.Empty;
    }
}
