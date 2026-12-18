using System.Linq;
using Robust.Shared.Map.Components;
using Robust.Shared.Utility;

namespace Content.Server.Mapping;

// Autosave of a z-level stack, which is keyed to one of its maps and saves the rest with it. As a mapper edits the
//      stack, the key is moved so that every stack, and every level taken out of one, is still autosaved exactly once.
public sealed partial class MappingSystem
{
    private readonly HashSet<EntityUid> _ksStackUids = [];

    /// <summary>
    ///     Saves <paramref name="uid"/>'s stack in its place, if it is in one of more than one.
    /// </summary>
    /// <returns>Whether it is in one, in which case nothing else is saved for it.</returns>
    private bool KsTryAutosaveStack(EntityUid uid, ResPath path)
    {
        if (!_zLevelStackFileSystem.TryGetLinkedStackMembers(uid, _ksStackUids))
            return false;

        // As the key itself is checked: a stack holding a map-initialised map, such as a round's, is not a mapping file.
        if (_ksStackUids.Any(memberUid => LifeStage(memberUid) >= EntityLifeStage.MapInitialized))
        {
            Log.Warning($"Can't autosave the z-level stack of {uid}; one of its maps is initialized. Removing from autosave.");
            _currentlyAutosaving.Remove(uid);
            return true;
        }

        _zLevelStackFileSystem.TrySaveStack(uid, path);
        return true;
    }

    /// <summary>
    ///     Before <paramref name="leavingUid"/> leaves its stack, by being detached or deleted: the rest of the stack keeps
    ///         the stack's autosave, and a detached level gets one of its own.
    /// </summary>
    public void KsLevelLeavingStack(EntityUid leavingUid, bool deleted)
    {
        if (!_zLevelStackFileSystem.TryGetLinkedStackMembers(leavingUid, _ksStackUids) ||
            !KsTryGetAutosaveKey(_ksStackUids, out var keyUid))
            return;

        var entry = _currentlyAutosaving[keyUid];
        _ksStackUids.Remove(leavingUid);

        if (keyUid == leavingUid)
        {
            _currentlyAutosaving.Remove(leavingUid);
            _currentlyAutosaving[_ksStackUids.First()] = entry;
        }

        // Its own name: saved into the stack's folder under the stack's, the two would overwrite each other.
        if (!deleted && TryComp<MapComponent>(leavingUid, out var mapComponent))
            _currentlyAutosaving[leavingUid] = (CalculateNextTime(), $"{entry.fileName}-level-{mapComponent.MapId}");
    }

    /// <summary>
    ///     Before the lone map <paramref name="joiningUid"/> joins <paramref name="stackMapUid"/>'s stack: if both are
    ///         autosaved, the stack's autosave saves it from now on, and its own stops.
    /// </summary>
    public void KsLevelJoiningStack(EntityUid joiningUid, EntityUid stackMapUid)
    {
        if (!_currentlyAutosaving.ContainsKey(joiningUid))
            return;

        _zLevelStackFileSystem.GetStackOrSelf(stackMapUid, _ksStackUids);
        if (KsTryGetAutosaveKey(_ksStackUids, out _))
            _currentlyAutosaving.Remove(joiningUid);
    }

    /// <summary>
    ///     Starts autosaving <paramref name="uid"/>, and the stack it is in, under <paramref name="name"/>, unless it
    ///         already is.
    /// </summary>
    public void KsStartAutosave(EntityUid uid, string name)
    {
        if (_autosaveEnabled)
            _currentlyAutosaving.TryAdd(uid, (CalculateNextTime(), name));
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> is autosaved under its own entry, rather than with a stack keyed elsewhere.
    /// </summary>
    public bool KsIsAutosaving(EntityUid uid)
    {
        return _currentlyAutosaving.ContainsKey(uid);
    }

    private bool KsTryGetAutosaveKey(HashSet<EntityUid> memberUids, out EntityUid keyUid)
    {
        foreach (var memberUid in memberUids)
        {
            if (!_currentlyAutosaving.ContainsKey(memberUid))
                continue;

            keyUid = memberUid;
            return true;
        }

        keyUid = default;
        return false;
    }
}
