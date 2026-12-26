using Content.Shared._KS14.Flood;
using Content.Shared.Doors.Components;
using Content.Shared.Mobs.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Puts the Flood's own structures in the place of the station's.
/// </summary>
public sealed partial class KsFloodReplacementSystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    private readonly HashSet<Entity<MobStateComponent>> _mobs = new();

    private static readonly SoundSpecifier ReplaceSound = KsFloodSounds.Collection("KsFloodBuild");

    /// <summary>
    /// Whether somebody is in an open doorway, and would be stuck in what replaces the door.
    /// </summary>
    public bool IsOccupied(EntityUid structureUid)
    {
        var transformComponent = Transform(structureUid);
        if (!_doorQuery.HasComp(structureUid) || transformComponent.GridUid is not { } gridUid ||
            !_gridQuery.TryComp(gridUid, out var gridComponent))
            return false;

        var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
        _mobs.Clear();
        _entityLookupSystem.GetLocalEntitiesIntersecting(gridUid, tile, _mobs, flags: LookupFlags.Uncontained, gridComp: gridComponent);
        foreach (var mob in _mobs)
        {
            // Somebody leaning on the door from the next tile is not in it.
            if (_mapSystem.TileIndicesFor(gridUid, gridComponent, Transform(mob).Coordinates) == tile)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Replaces a structure, unless somebody is in it.
    /// </summary>
    public bool TryReplace(EntityUid structureUid, EntProtoId replacement)
    {
        if (IsOccupied(structureUid))
            return false;

        var coordinates = Transform(structureUid).Coordinates;
        Del(structureUid);
        _audioSystem.PlayPvs(ReplaceSound, SpawnAtPosition(replacement, coordinates));
        return true;
    }
}
