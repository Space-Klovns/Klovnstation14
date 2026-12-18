using System.Linq;
using Content.Server.Administration;
using Content.Server.Mapping;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.ContentPack;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Utility;

namespace Content.Server._KS14.ZLevel.Mapping;

/// <summary>
///     The commands that save and load a z-level stack as one file. Loading is for mapping: the maps come back paused and
///         not map-initialised.
/// </summary>
[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsZLevelSaveStackCommand : LocalizedEntityCommands
{
    [Dependency] private IResourceManager _resourceManager = default!;
    [Dependency] private KsZLevelStackFileSystem _stackFileSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;

    private readonly HashSet<EntityUid> _memberUids = [];

    public override string Command => "zlevel_savestack";

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length switch
        {
            1 => CompletionResult.FromHintOptions(CompletionHelper.MapIds(EntityManager), Loc.GetString("cmd-zlevel_savestack-hint-map")),
            2 => CompletionResult.FromHintOptions(CompletionHelper.UserFilePath(args[1], _resourceManager.UserData), Loc.GetString("cmd-zlevel_savestack-hint-path")),
            3 => CompletionResult.FromHint(Loc.GetString("cmd-zlevel_savestack-hint-force")),
            _ => CompletionResult.Empty,
        };
    }

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length is < 2 or > 3 || !int.TryParse(args[0], out var intMapId))
        {
            shell.WriteLine(Help);
            return;
        }

        var mapId = new MapId(intMapId);
        if (mapId == MapId.Nullspace || !_mapSystem.TryGetMap(mapId, out var mapUid))
        {
            shell.WriteError(Loc.GetString("cmd-zlevel_savestack-not-exist"));
            return;
        }

        // As savemap does: a map that is running is not what a mapper means to be saving.
        _stackFileSystem.GetStackOrSelf(mapUid.Value, _memberUids);
        var force = args.Length == 3 && bool.TryParse(args[2], out var parsedForce) && parsedForce;
        if (!force && _memberUids.Any(memberUid => _mapSystem.IsInitialized(memberUid)))
        {
            shell.WriteError(Loc.GetString("cmd-zlevel_savestack-init-warning"));
            return;
        }

        shell.WriteLine(Loc.GetString("cmd-zlevel_savestack-attempt", ("count", _memberUids.Count), ("path", args[1])));
        if (_stackFileSystem.TrySaveStack(mapUid.Value, new ResPath(args[1])))
            shell.WriteLine(Loc.GetString("cmd-zlevel_savestack-success"));
        else
            shell.WriteError(Loc.GetString("cmd-zlevel_savestack-error"));
    }
}

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsZLevelLoadStackCommand : LocalizedEntityCommands
{
    [Dependency] private IResourceManager _resourceManager = default!;
    [Dependency] private KsZLevelStackFileSystem _stackFileSystem = default!;

    private readonly List<Entity<MapComponent>> _loadedMaps = [];

    public override string Command => "zlevel_loadstack";

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length == 1
            ? CompletionResult.FromHintOptions(CompletionHelper.UserFilePath(args[0], _resourceManager.UserData), Loc.GetString("cmd-zlevel_loadstack-hint-path"))
            : CompletionResult.Empty;
    }

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteLine(Help);
            return;
        }

        if (!_stackFileSystem.TryLoadStack(new ResPath(args[0]), _loadedMaps))
        {
            shell.WriteError(Loc.GetString("cmd-zlevel_loadstack-error"));
            return;
        }

        shell.WriteLine(Loc.GetString("cmd-zlevel_loadstack-success",
            ("path", args[0]),
            ("mapIds", string.Join(", ", _loadedMaps.Select(loadedMap => loadedMap.Comp.MapId.ToString())))));
    }
}

/// <summary>
///     <c>mapping</c>, on a stack loaded from a file.
/// </summary>
[AdminCommand(AdminFlags.Server | AdminFlags.Mapping)]
public sealed partial class KsZLevelMappingCommand : LocalizedEntityCommands
{
    [Dependency] private IResourceManager _resourceManager = default!;
    [Dependency] private KsZLevelStackFileSystem _stackFileSystem = default!;
    [Dependency] private MappingSystem _mappingSystem = default!;

    private readonly List<Entity<MapComponent>> _loadedMaps = [];
    private readonly HashSet<EntityUid> _autosavedUids = [];
    private readonly HashSet<EntityUid> _stackUids = [];

    public override string Command => "zlevel_mapping";

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length == 1
            ? CompletionResult.FromHintOptions(CompletionHelper.UserFilePath(args[0], _resourceManager.UserData), Loc.GetString("cmd-zlevel_mapping-hint-path"))
            : CompletionResult.Empty;
    }

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player)
        {
            shell.WriteError(Loc.GetString("shell-cannot-run-command-from-server"));
            return;
        }

        if (args.Length != 1)
        {
            shell.WriteLine(Help);
            return;
        }

        var path = new ResPath(args[0]);
        if (!_stackFileSystem.TryLoadStack(path, _loadedMaps) || _loadedMaps.Count == 0)
        {
            shell.WriteError(Loc.GetString("cmd-zlevel_loadstack-error"));
            return;
        }

        // Where the mapper lands, and what is autosaved (with the rest of its stack): the bottom.
        var bottomMap = _loadedMaps[0];
        _mappingSystem.StartMapping(shell, player, bottomMap.Owner, path.FilenameWithoutExtension, bottomMap.Comp.MapId);

        // Anything else in the file, each other stack and each lone map, is autosaved on its own.
        _stackFileSystem.GetStackOrSelf(bottomMap.Owner, _autosavedUids);
        foreach (var loadedMap in _loadedMaps)
        {
            if (!_autosavedUids.Add(loadedMap.Owner))
                continue;

            _mappingSystem.KsStartAutosave(loadedMap.Owner, $"{path.FilenameWithoutExtension}-level-{loadedMap.Comp.MapId}");
            _stackFileSystem.GetStackOrSelf(loadedMap.Owner, _stackUids);
            _autosavedUids.UnionWith(_stackUids);
        }

        shell.WriteLine(Loc.GetString("cmd-zlevel_mapping-success",
            ("path", args[0]),
            ("mapIds", string.Join(", ", _loadedMaps.Select(loadedMap => loadedMap.Comp.MapId.ToString())))));
    }
}
