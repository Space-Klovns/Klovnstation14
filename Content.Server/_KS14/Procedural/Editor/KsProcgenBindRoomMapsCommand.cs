using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._KS14.Procedural.Editor;

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsProcgenBindRoomMapsCommand : LocalizedEntityCommands
{
    [Dependency] private KsProcgenProjectLibrarySystem _projects = default!;
    [Dependency] private KsProcgenRoomMapCaptureSystem _maps = default!;
    public override string Command => "ksprocgen_bind_room_maps";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 3 || args[0].Length != 32)
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_bind_room_maps-help"));
            return;
        }
        var sprites = args[1] == "--sprites";
        var firstBinding = sprites ? 2 : 1;
        var bindingArguments = args.Length - firstBinding;
        if (bindingArguments is < 2 or > 128 || bindingArguments % 2 != 0)
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_bind_room_maps-help"));
            return;
        }
        var bindings = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = firstBinding; index < args.Length; index += 2)
        {
            if (args[index].Length is < 1 or > 256 || args[index + 1].Length is < 1 or > 1024 ||
                !bindings.TryAdd(args[index], args[index + 1]))
            {
                shell.WriteError(Loc.GetString("cmd-ksprocgen_bind_room_maps-help"));
                return;
            }
        }
        var limits = new KsProcgenRoomMapCaptureLimits
        {
            Definitions = new() { Resources = new() { CaptureDeclaredSpriteResources = sprites } },
        };
        if (!_projects.TryLoad(args[0], out var project, out var source, out var issue) ||
            !_maps.TryCapture(project!, bindings, out var maps, out issue, limits: limits) ||
            !_projects.TrySaveSourceWithRoomMaps(source!, maps!, out var key, out issue))
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_bind_room_maps-failed", ("reason", issue!.Code)));
            return;
        }
        shell.WriteLine(Loc.GetString("cmd-ksprocgen_bind_room_maps-saved", ("key", key!),
            ("document", project!.DocumentId), ("revision", project.Revision)));
    }
}
