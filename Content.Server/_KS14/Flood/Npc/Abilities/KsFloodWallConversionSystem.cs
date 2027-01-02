using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using Content.Server._KS14.Flood.Biomass;
using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.NPC.Utility;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions.Components;
using Content.Shared.Interaction;
using Content.Shared.Whitelist;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Tiles;
using Content.Shared._KS14.Planet;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Npc.Abilities;

/// <summary>
/// Replaces station walls, windows and doors with biomass, as listed on <see cref="KsFloodWallConverterComponent"/>. Only the server's autonomous constructor plan performs this work.
/// </summary>
public sealed partial class KsFloodWallConversionSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private KsFloodReplacementSystem _replacementSystem = default!;
    [Dependency] private KsFloodTileSystem _tileSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private EntityWhitelistSystem _whitelistSystem = default!;
    [Dependency] private KsPlanetWrapSystem _planetWrapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private EntityQuery<KsFloodWallClaimComponent> _claimQuery = default!;
    [Dependency] private EntityQuery<KsFloodWallConverterComponent> _converterQuery = default!;

    private readonly HashSet<EntityUid> _nearbyStructures = new();
    private readonly List<Vector2> _searchCentres = new();

    /// <summary>
    /// Adds everything within range that is worth setting off for: the constructor could convert it, nobody else is, and
    /// it has not lately given up on it.
    /// </summary>
    public void GetWorthConverting(Entity<KsFloodWallConverterComponent?> builder, float range, HashSet<EntityUid> walls)
    {
        if (!_converterQuery.Resolve(builder.Owner, ref builder.Comp, logMissing: false))
            return;

        var mapCoordinates = _transformSystem.GetMapCoordinates(builder.Owner);
        _nearbyStructures.Clear();
        _planetWrapSystem.SearchCentres(mapCoordinates.MapId, mapCoordinates.Position, range, _searchCentres);
        foreach (var centre in _searchCentres)
        {
            _entityLookupSystem.GetEntitiesInRange(mapCoordinates.MapId, centre, range, _nearbyStructures, LookupFlags.Static);
        }

        foreach (var structureUid in _nearbyStructures)
        {
            if (IsOnSameGrid(builder.Owner, structureUid) &&
                !NpcExpiringMap.IsLive(builder.Comp.IgnoredWalls, structureUid, _gameTiming.CurTime) &&
                TryGetConversion(builder, structureUid, out _) &&
                !IsClaimedByAnother(builder.Owner, structureUid))
                walls.Add(structureUid);
        }
    }

    /// <summary>
    /// Gets what the constructor turns a wall or window into, if it can now and the wall stands on a floor. The first
    /// conversion that matches decides, even if the hive is not yet at its stage.
    /// </summary>
    public bool TryGetConversion(Entity<KsFloodWallConverterComponent?> builder,
        EntityUid wall,
        [NotNullWhen(true)] out KsFloodWallConversion? conversion)
    {
        conversion = null;
        if (TerminatingOrDeleted(wall) || EntityManager.IsQueuedForDeletion(wall) ||
            !_converterQuery.Resolve(builder.Owner, ref builder.Comp, logMissing: false))
            return false;

        var prototypeId = Prototype(wall)?.ID;
        foreach (var candidate in builder.Comp.Conversions)
        {
            if (!Matches(candidate, wall, prototypeId))
                continue;

            if (!IsStageReached(candidate) || !_tileSystem.IsAnchoredToFloor(wall))
                return false;

            conversion = candidate;
            return true;
        }

        return false;
    }

    private bool Matches(KsFloodWallConversion conversion, EntityUid wall, string? prototypeId)
        => (prototypeId != null && conversion.Prototypes.Contains(prototypeId) ||
            _whitelistSystem.IsWhitelistPass(conversion.Whitelist, wall)) &&
           _whitelistSystem.IsWhitelistFailOrNull(conversion.Blacklist, wall);

    /// <summary>
    /// How long a conversion takes the hive as large as it is now.
    /// </summary>
    public TimeSpan GetDuration(KsFloodWallConversion conversion)
        => conversion.Duration / _hiveSystem.GetConversionSpeed();

    /// <summary>
    /// Whether a constructor should go on waiting for somebody to leave a door that it finished with at a given time.
    /// </summary>
    public bool WaitsForOccupant(Entity<KsFloodWallConverterComponent?> builder, TimeSpan finishTime)
        => _converterQuery.Resolve(builder.Owner, ref builder.Comp, logMissing: false) &&
           _gameTiming.CurTime < finishTime + builder.Comp.OccupiedPatience;

    private bool IsStageReached(KsFloodWallConversion conversion)
        => conversion.BuildAction is not { } buildAction ||
           ProtoMan.Index(buildAction).TryComp<WorldTargetActionComponent>(out var actionComponent, Factory) &&
           actionComponent.Event is KsFloodBuildActionEvent buildEvent &&
           _hiveSystem.GetState().Stage >= buildEvent.MinimumStage;

    /// <summary>
    /// Whether this autonomous constructor can work on the wall from where it stands.
    /// </summary>
    public bool CanWork(EntityUid builderUid, EntityUid wall)
        => !TerminatingOrDeleted(builderUid) &&
           _formSystem.IsActive(builderUid) && _formSystem.IsAutonomous(builderUid) &&
           TryGetConversion(builderUid, wall, out _) && IsOnSameGrid(builderUid, wall) &&
           _actionBlockerSystem.CanInteract(builderUid, wall) &&
           _interactionSystem.InRangeUnobstructed(builderUid, wall, SharedInteractionSystem.InteractionRange);

    private bool IsOnSameGrid(EntityUid builderUid, EntityUid wall)
        => Transform(builderUid).GridUid == Transform(wall).GridUid;

    /// <summary>
    /// Leaves a wall out of the constructor's searches for a while, as it cannot get to it or work on it.
    /// </summary>
    public void IgnoreWall(Entity<KsFloodWallConverterComponent?> entity, EntityUid wall)
    {
        if (!_converterQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return;

        var now = _gameTiming.CurTime;
        NpcExpiringMap.PruneExpired(entity.Comp.IgnoredWalls, now);

        // It gives up on one wall a plan. Left to lapse one by one, the first of many would be back before it got to the
        // last, and it would never reach a wall beyond them.
        var until = now + entity.Comp.IgnoreDuration;
        foreach (var ignoredUid in entity.Comp.IgnoredWalls.Keys.ToArray())
        {
            entity.Comp.IgnoredWalls[ignoredUid] = until;
        }

        entity.Comp.IgnoredWalls[wall] = until;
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
    /// The final conversion revalidates the target so two constructors cannot replace the same wall. Also fails while
    /// somebody is standing in a door.
    /// </summary>
    public bool TryConvert(EntityUid builderUid, EntityUid wall)
    {
        return CanWork(builderUid, wall) && TryGetConversion(builderUid, wall, out var conversion) &&
               _replacementSystem.TryReplace(wall, conversion.Replacement);
    }
}
