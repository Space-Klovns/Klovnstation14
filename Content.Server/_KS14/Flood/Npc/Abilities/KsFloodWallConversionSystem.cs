using Content.Server.GameTicking.Rules.VariationPass.Components.ReplacementMarkers;
using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.NPC.Utility;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions.Components;
using Content.Shared.Interaction;
using Content.Shared._KS14.Flood;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Tiles;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Npc.Abilities;

/// <summary>
/// Replaces ordinary station walls and windows with biomass, and reinforced walls once the hive can build its own. Only the server's autonomous constructor plan performs this work.
/// </summary>
public sealed partial class KsFloodWallConversionSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private KsFloodTileSystem _tileSystem = default!;
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private EntityQuery<KsFloodWallClaimComponent> _claimQuery = default!;
    [Dependency] private EntityQuery<KsFloodWallConverterComponent> _converterQuery = default!;
    [Dependency] private EntityQuery<WallReplacementMarkerComponent> _wallQuery = default!;
    [Dependency] private EntityQuery<ReinforcedWallReplacementMarkerComponent> _reinforcedWallQuery = default!;

    /// <summary>
    /// Ordinary windows are told by prototype: reinforced, plasma and diagonal ones inherit everything else from them.
    /// </summary>
    private static readonly HashSet<EntProtoId> OrdinaryWindows = [ "Window", "TintedWindow" ];

    /// <summary>
    /// The action that builds a reinforced Flood wall: its stage is also the one from which station ones convert.
    /// </summary>
    private static readonly EntProtoId ReinforcedBuildAction = "KsFloodActionReinforcedWall";

    private static readonly SoundSpecifier ConvertSound = KsFloodSounds.Collection("KsFloodBuild");

    /// <summary>
    /// Whether something is a wall or window that the hive can convert now, and stands on a floor.
    /// </summary>
    public bool IsConvertible(EntityUid wall)
        => !TerminatingOrDeleted(wall) && !EntityManager.IsQueuedForDeletion(wall) &&
           (IsOrdinaryWall(wall) || IsOrdinaryWindow(wall) || IsReinforcedWall(wall) && CanConvertReinforced()) &&
           _tileSystem.IsAnchoredToFloor(wall);

    /// <summary>
    /// Uses the station variation system's ordinary-wall marker, not the reinforced-wall marker.
    /// This also excludes machinery, diagonal walls and special walls without that marker.
    /// </summary>
    private bool IsOrdinaryWall(EntityUid uid)
        => _wallQuery.HasComp(uid) && !IsReinforcedWall(uid);

    /// <summary>
    /// Whether something is a reinforced station wall.
    /// </summary>
    public bool IsReinforcedWall(EntityUid uid)
        => _reinforcedWallQuery.HasComp(uid);

    private bool CanConvertReinforced()
        => ProtoMan.Index(ReinforcedBuildAction).TryComp<WorldTargetActionComponent>(out var actionComponent, Factory) &&
           actionComponent.Event is KsFloodBuildActionEvent buildEvent &&
           _hiveSystem.GetState().Stage >= buildEvent.MinimumStage;

    /// <summary>
    /// Whether something is a full-tile window of plain glass.
    /// </summary>
    public bool IsOrdinaryWindow(EntityUid uid)
        => Prototype(uid) is { } prototype && OrdinaryWindows.Contains(prototype.ID);

    /// <summary>
    /// Whether this autonomous constructor can work on the wall from where it stands.
    /// </summary>
    public bool CanWork(EntityUid builderUid, EntityUid wall)
        => !TerminatingOrDeleted(builderUid) &&
           _formSystem.IsActive(builderUid) && _formSystem.IsAutonomous(builderUid) &&
           IsConvertible(wall) && IsOnSameGrid(builderUid, wall) &&
           _actionBlockerSystem.CanInteract(builderUid, wall) &&
           _interactionSystem.InRangeUnobstructed(builderUid, wall, SharedInteractionSystem.InteractionRange);

    private bool IsOnSameGrid(EntityUid builderUid, EntityUid wall)
        => Transform(builderUid).GridUid == Transform(wall).GridUid;

    /// <summary>
    /// Whether a wall is worth setting off for: the constructor could convert it, nobody else is, and it has not lately
    /// given up on it.
    /// </summary>
    public bool IsWorthConverting(EntityUid builderUid, EntityUid wall)
        => IsOnSameGrid(builderUid, wall) && !IsIgnored(builderUid, wall) && IsConvertible(wall) &&
           !IsClaimedByAnother(builderUid, wall);

    private bool IsIgnored(EntityUid builderUid, EntityUid wall)
        => _converterQuery.TryComp(builderUid, out var converterComponent) &&
           NpcExpiringMap.IsLive(converterComponent.IgnoredWalls, wall, _gameTiming.CurTime);

    /// <summary>
    /// Leaves a wall out of the constructor's searches for a while, as it cannot get to it or work on it.
    /// </summary>
    public void IgnoreWall(Entity<KsFloodWallConverterComponent?> entity, EntityUid wall)
    {
        if (!_converterQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return;

        var now = _gameTiming.CurTime;
        NpcExpiringMap.PruneExpired(entity.Comp.IgnoredWalls, now);
        entity.Comp.IgnoredWalls[wall] = now + entity.Comp.IgnoreDuration;
    }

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
