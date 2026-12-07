using System.Globalization;
using System.Linq;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural.Editor;

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsProcgenRoomMapInspectCommand : LocalizedEntityCommands
{
    private const int GridsPerPage = 16;
    [Dependency] private KsProcgenRoomMapCaptureSystem _maps = default!;
    [Dependency] private ITileDefinitionManager _tiles = default!;
    public override string Command => "ksprocgen_room_map_inspect";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var page = 1;
        if (args.Length is < 1 or > 2 || args.Length == 2 &&
            (!int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out page) || page < 1))
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_room_map_inspect-help"));
            return;
        }
        if (!_maps.TryInspectResource(args[0], out var map, out var issue))
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_room_map_inspect-failed", ("reason", issue!.Code)));
            return;
        }
        var pages = Math.Max(1, (map!.Grids.Count + GridsPerPage - 1) / GridsPerPage);
        if (page > pages)
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_room_map_inspect-page", ("pages", pages)));
            return;
        }
        shell.WriteLine(Loc.GetString("cmd-ksprocgen_room_map_inspect-source", ("path", map.ResourcePath),
            ("fingerprint", "sha256:" + map.Sha256), ("format", map.Format), ("entities", map.EntityCount),
            ("grids", map.Grids.Count), ("page", page), ("pages", pages)));
        foreach (var grid in map.Grids.Skip((page - 1) * GridsPerPage).Take(GridsPerPage))
            WriteGrid(shell, grid);
    }

    private void WriteGrid(IConsoleShell shell, KsProcgenCapturedMapGrid grid)
    {
        var occupied = 0;
        var unknown = 0;
        var minimum = new Vector2i(int.MaxValue, int.MaxValue);
        var maximum = new Vector2i(int.MinValue, int.MinValue);
        var tileBindings = new Dictionary<string, bool?>(StringComparer.Ordinal);
        foreach (var tile in grid.Tiles)
        {
            if (!tileBindings.TryGetValue(tile.PrototypeId, out var filled))
            {
                filled = _tiles.TryGetDefinition(tile.PrototypeId, out var definition) ? definition.TileId != 0 : null;
                tileBindings.Add(tile.PrototypeId, filled);
            }
            if (filled == null) { unknown++; continue; }
            if (filled == false) continue;
            occupied++;
            minimum = new(Math.Min(minimum.X, tile.Cell.X), Math.Min(minimum.Y, tile.Cell.Y));
            maximum = new(Math.Max(maximum.X, tile.Cell.X), Math.Max(maximum.Y, tile.Cell.Y));
        }
        var bounds = occupied == 0 ? "-" : FormattableString.Invariant($"({minimum.X}, {minimum.Y}) .. ({maximum.X}, {maximum.Y})");
        shell.WriteLine(Loc.GetString("cmd-ksprocgen_room_map_inspect-grid", ("uid", grid.YamlUid), ("size", grid.TileSize),
            ("occupied", occupied), ("bounds", bounds), ("unknown", unknown)));
    }
}
