using Content.Server.Administration;
using Content.Server.EUI;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Procedural.Editor;

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsProcgenHostedEditorCommand : LocalizedEntityCommands
{
    [Dependency] private EuiManager _euis = default!;
    public override string Command => "ksprocgen_host_editor";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var player = shell.Player;
        if (player == null || args.Length != 2 || args[1].Length is < 1 or > 64 ||
            !NetEntity.TryParse(args[0], out var networkGrid) ||
            !EntityManager.TryGetEntity(networkGrid, out var grid) || grid == null ||
            !EntityManager.HasComponent<MapGridComponent>(grid.Value))
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_host_editor-help"));
            return;
        }
        _euis.OpenEui(new KsProcgenHostedEditorEui(grid.Value, args[1]), player);
    }
}
