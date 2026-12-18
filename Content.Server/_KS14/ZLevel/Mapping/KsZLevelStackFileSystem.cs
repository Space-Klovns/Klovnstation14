using Content.Shared._KS14.ZLevel;
using Robust.Shared.ContentPack;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Utility;

namespace Content.Server._KS14.ZLevel.Mapping;

/// <summary>
///     Saves and loads a z-level stack as one file, so that what links the levels is saved with them.
/// </summary>
public sealed partial class KsZLevelStackFileSystem : EntitySystem
{
    [Dependency] private IResourceManager _resourceManager = default!;
    [Dependency] private KsZLevelSystem _zLevelSystem = default!;
    [Dependency] private MapLoaderSystem _mapLoaderSystem = default!;

    private readonly List<Entity<KsZLevelComponent>> _stackMembers = [];
    private readonly HashSet<EntityUid> _savedUids = [];

    /// <summary>
    ///     Fills <paramref name="memberUids"/> with every map in <paramref name="mapUid"/>'s stack, itself included.
    /// </summary>
    /// <returns>Whether it is a z-level at all.</returns>
    public bool TryGetStackMembers(EntityUid mapUid, HashSet<EntityUid> memberUids)
    {
        memberUids.Clear();
        if (!_zLevelSystem.TryGetStack(mapUid, _stackMembers))
            return false;

        foreach (var memberEntity in _stackMembers)
            memberUids.Add(memberEntity.Owner);

        return true;
    }

    /// <summary>
    ///     Fills <paramref name="memberUids"/> with <paramref name="mapUid"/>'s stack, or with only itself if it is not a
    ///         z-level: a map that is not one is a stack of itself.
    /// </summary>
    public void GetStackOrSelf(EntityUid mapUid, HashSet<EntityUid> memberUids)
    {
        if (!TryGetStackMembers(mapUid, memberUids))
            memberUids.Add(mapUid);
    }

    /// <summary>
    ///     Fills <paramref name="memberUids"/> as <see cref="TryGetStackMembers"/> does, but only for a stack of more than
    ///         one: a map on its own is saved as the map it is.
    /// </summary>
    public bool TryGetLinkedStackMembers(EntityUid mapUid, HashSet<EntityUid> memberUids)
    {
        return TryGetStackMembers(mapUid, memberUids) && memberUids.Count > 1;
    }

    /// <summary>
    ///     Saves every map in <paramref name="mapUid"/>'s stack to one file.
    /// </summary>
    public bool TrySaveStack(EntityUid mapUid, ResPath path)
    {
        GetStackOrSelf(mapUid, _savedUids);
        return TrySaveMaps(_savedUids, path);
    }

    /// <summary>
    ///     As <see cref="TrySaveStack"/>, but only for a stack of more than one.
    /// </summary>
    /// <returns>False if it is not one, in which case nothing was saved.</returns>
    public bool TrySaveLinkedStack(EntityUid mapUid, ResPath path)
    {
        return TryGetLinkedStackMembers(mapUid, _savedUids) && TrySaveMaps(_savedUids, path);
    }

    private bool TrySaveMaps(HashSet<EntityUid> mapUids, ResPath path)
    {
        // Autosave paths are not rooted, as the engine's own saving takes them.
        path = path.ToRootedPath();
        _resourceManager.UserData.CreateDir(path.Directory);
        return _mapLoaderSystem.TrySaveGeneric(mapUids, path, out _);
    }

    /// <summary>
    ///     Loads a file of maps for mapping: paused and not map-initialised, and keeping the uids the file gave them so that
    ///         saving it again changes little.
    /// </summary>
    /// <param name="mapEntities">The maps that were loaded, each stack of them bottom to top.</param>
    public bool TryLoadStack(ResPath path, List<Entity<MapComponent>> mapEntities)
    {
        mapEntities.Clear();

        var options = new MapLoadOptions
        {
            DeserializationOptions = new DeserializationOptions { StoreYamlUids = true, PauseMaps = true },
        };

        if (!_mapLoaderSystem.TryLoadGeneric(path, out var result, options))
            return false;

        var seenUids = new HashSet<EntityUid>();
        foreach (var loadedMap in result.Maps)
        {
            if (seenUids.Contains(loadedMap.Owner))
                continue;

            if (!_zLevelSystem.TryGetStack(loadedMap.Owner, _stackMembers))
            {
                seenUids.Add(loadedMap.Owner);
                mapEntities.Add(loadedMap);
                continue;
            }

            foreach (var memberEntity in _stackMembers)
            {
                if (seenUids.Add(memberEntity.Owner) && TryComp<MapComponent>(memberEntity.Owner, out var mapComponent))
                    mapEntities.Add((memberEntity.Owner, mapComponent));
            }
        }

        return true;
    }
}
