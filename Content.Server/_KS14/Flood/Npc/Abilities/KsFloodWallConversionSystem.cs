using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Content.Shared._KS14.Flood;
using Content.Server._KS14.Flood.Forms;
using Content.Server.GameTicking.Rules.VariationPass.Components.ReplacementMarkers;
using Content.Shared._KS14.Flood.Tiles;
using Content.Shared.ActionBlocker;
using Content.Shared.Interaction;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood.Npc.Abilities;

/// <summary>
/// Replaces ordinary station walls with biomass. Only the server's autonomous constructor plan performs this work.
/// </summary>
public sealed partial class KsFloodWallConversionSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audioSystem = default!;

    private static readonly SoundSpecifier ConvertSound = KsFloodSounds.Collection("KsFloodBuild");

    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodTileSystem _tileSystem = default!;
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private EntityQuery<KsFloodWallClaimComponent> _claimQuery = default!;
    [Dependency] private EntityQuery<WallReplacementMarkerComponent> _wallQuery = default!;
    [Dependency] private EntityQuery<ReinforcedWallReplacementMarkerComponent> _reinforcedWallQuery = default!;

    /// <summary>
    /// Uses the station variation system's ordinary-wall marker, not the reinforced-wall marker.
    /// This also excludes windows, machinery, diagonal walls and special walls without that marker.
    /// </summary>
    public bool IsConvertible(EntityUid wall)
        => !TerminatingOrDeleted(wall) && !EntityManager.IsQueuedForDeletion(wall) &&
           _wallQuery.HasComp(wall) && !_reinforcedWallQuery.HasComp(wall) && _tileSystem.IsAnchoredToFloor(wall);

    /// <summary>
    /// Whether this autonomous constructor can work on the wall from where it stands.
    /// </summary>
    public bool CanWork(EntityUid builderUid, EntityUid wall)
        => !TerminatingOrDeleted(builderUid) &&
           _formSystem.IsActive(builderUid) && _formSystem.IsAutonomous(builderUid) &&
           IsConvertible(wall) && Transform(builderUid).GridUid == Transform(wall).GridUid &&
           _actionBlockerSystem.CanInteract(builderUid, wall) &&
           _interactionSystem.InRangeUnobstructed(builderUid, wall, SharedInteractionSystem.InteractionRange);

    /// <summary>
    /// Whether another constructor is at work on the wall.
    /// </summary>
    public bool IsClaimedByAnother(EntityUid builderUid, EntityUid wall)
        => _claimQuery.TryComp(wall, out var claimComponent) && claimComponent.Builder != builderUid &&
           CanWork(claimComponent.Builder, wall);

    /// <summary>
    /// Marks the wall as being worked on, unless another constructor already is.
    /// </summary>
    public void Claim(EntityUid builderUid, EntityUid wall)
    {
        if (CanWork(builderUid, wall) && !IsClaimedByAnother(builderUid, wall))
            EnsureComp<KsFloodWallClaimComponent>(wall).Builder = builderUid;
    }

    /// <summary>
    /// Gives up the constructor's own claim on a wall.
    /// </summary>
    public void Release(EntityUid builderUid, EntityUid wall)
    {
        if (_claimQuery.TryComp(wall, out var claimComponent) && claimComponent.Builder == builderUid)
            RemComp<KsFloodWallClaimComponent>(wall);
    }

    /// <summary>
    /// The final conversion revalidates the target so two constructors cannot replace the same wall.
    /// </summary>
    public bool TryConvert(EntityUid builderUid, EntityUid wall, EntProtoId replacement)
    {
        if (!CanWork(builderUid, wall))
            return false;

        var coordinates = Transform(wall).Coordinates;
        Del(wall);
        _audioSystem.PlayPvs(ConvertSound, SpawnAtPosition(replacement, coordinates));
        return true;
    }
}
