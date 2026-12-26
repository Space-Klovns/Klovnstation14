using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared._KS14.Minigames.Modifiers;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Traits.Assorted;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Minigames.Modifiers.Effects;

/// <summary>
///     Modifiers that move bodies: Random Teleports, Forcefield Trail and Paraplegic. Server only: teleports move the
///         body and spawn forcefields the client does not predict.
/// </summary>
public sealed partial class KsModifierMobilitySystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedBuckleSystem _buckle = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private PullingSystem _pulling = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private KsModifierArenaTilesSystem _arenaTiles = default!;

    private static readonly SoundSpecifier TeleportDeparture = new SoundPathSpecifier("/Audio/Effects/teleport_departure.ogg");
    private static readonly SoundSpecifier TeleportArrival = new SoundPathSpecifier("/Audio/Effects/teleport_arrival.ogg");
    private static readonly EntProtoId Wheelchair = "VehicleWheelchair";

    #region Teleports

    [SubscribeLocalEvent]
    private void OnTeleportStartup(Entity<KsModifierTeleportsComponent> ent, ref ComponentStartup args)
        => ent.Comp.NextTeleport = _gameTiming.CurTime + Interval(ent.Comp.Value);

    private void TickTeleport(Entity<KsModifierTeleportsComponent> ent, TimeSpan now)
    {
        if (now < ent.Comp.NextTeleport)
            return;

        // Rescheduled whether or not this one goes ahead, so a blocked attempt waits an interval rather than every tick.
        ent.Comp.NextTeleport = now + Interval(ent.Comp.Value);

        // Moving something inside a container would pull it out from under the container without removing it.
        if (_mobState.IsDead(ent.Owner) || _container.IsEntityOrParentInContainer(ent.Owner))
            return;

        // A buckled body (Paraplegic's wheelchair) is moved with what it is strapped to; one strapped to something
        //      anchored stays put.
        var moved = ent.Owner;
        if (TryComp<BuckleComponent>(ent.Owner, out var buckle) && buckle.BuckledTo is { } strap)
        {
            if (Transform(strap).Anchored)
                return;

            moved = strap;
        }

        var transform = Transform(moved);
        if (!_arenaTiles.TryPickFreeTile(transform.MapUid, out var destination))
            return;

        StopPulls(ent.Owner);
        if (moved != ent.Owner)
            StopPulls(moved);

        _audio.PlayPvs(TeleportDeparture, transform.Coordinates);
        _transform.SetCoordinates(moved, destination);
        _audio.PlayPvs(TeleportArrival, destination);
    }

    /// <summary>
    ///     Lets go of whatever pulls this and whatever it pulls. The joint of a pull has no length limit it breaks at, so
    ///         a teleport would yank the two back together across the arena.
    /// </summary>
    private void StopPulls(EntityUid uid)
    {
        if (TryComp<PullableComponent>(uid, out var pullableComponent) && _pulling.IsPulled(uid, pullableComponent))
            _pulling.TryStopPull(uid, pullableComponent);

        if (TryComp<PullerComponent>(uid, out var pullerComponent) &&
            pullerComponent.Pulling is { } pulledUid &&
            TryComp<PullableComponent>(pulledUid, out var pulledComponent))
            _pulling.TryStopPull(pulledUid, pulledComponent);
    }

    private TimeSpan Interval(float value)
        => TimeSpan.FromSeconds(value * _random.NextFloat(0.5f, 1.5f));

    #endregion

    #region Forcefield trail

    private void TickTrail(Entity<KsModifierForcefieldTrailComponent> ent)
    {
        // A corpse thrown about by a blast leaves no trail.
        if (_mobState.IsDead(ent.Owner))
            return;

        var transform = Transform(ent.Owner);
        if (transform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var gridComp))
            return;

        var tile = _map.LocalToTile(gridUid, gridComp, transform.Coordinates);
        if (ent.Comp.LastGrid == gridUid && ent.Comp.LastTile == tile)
            return;

        // Only the tile just left gets a field, so nobody is trapped in their own.
        if (ent.Comp.LastGrid is { } lastGrid && ent.Comp.LastTile is { } lastTile)
            SpawnTrail(ent, lastGrid, lastTile);

        ent.Comp.LastGrid = gridUid;
        ent.Comp.LastTile = tile;
    }

    private void SpawnTrail(Entity<KsModifierForcefieldTrailComponent> ent, EntityUid grid, Vector2i tile)
    {
        if (HasForcefield(grid, tile, ent.Comp.Forcefield))
            return;

        var forcefield = Spawn(ent.Comp.Forcefield, _map.ToCenterCoordinates(grid, tile));
        EnsureComp<TimedDespawnComponent>(forcefield).Lifetime = ent.Comp.Value;
    }

    private bool HasForcefield(EntityUid grid, Vector2i tile, EntProtoId prototype)
    {
        var gridComp = Comp<MapGridComponent>(grid);
        var anchored = _map.GetAnchoredEntities(grid, gridComp, tile);
        while (anchored.MoveNext(out var uid))
        {
            if (MetaData(uid.Value).EntityPrototype?.ID == prototype.Id)
                return true;
        }

        return false;
    }

    #endregion

    #region Paraplegic

    [SubscribeLocalEvent]
    private void OnParaplegicStartup(Entity<KsModifierParaplegicComponent> ent, ref ComponentStartup args)
    {
        EnsureComp<LegsParalyzedComponent>(ent.Owner);
        var chair = Spawn(Wheelchair, Transform(ent.Owner).Coordinates);
        ent.Comp.Wheelchair = chair;
        _buckle.TryBuckle(ent.Owner, ent.Owner, chair, popup: false);
    }

    // A body deleted with its chair still about (one that never made it into the match) takes the chair with it.
    [SubscribeLocalEvent]
    private void OnParaplegicShutdown(Entity<KsModifierParaplegicComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent.Owner) && ent.Comp.Wheelchair is { } chair)
            QueueDel(chair);
    }

    #endregion

    public override void Update(float frameTime)
    {
        var now = _gameTiming.CurTime;

        var teleportQuery = EntityQueryEnumerator<KsModifierTeleportsComponent>();
        while (teleportQuery.MoveNext(out var uid, out var teleport))
            TickTeleport((uid, teleport), now);

        var trailQuery = EntityQueryEnumerator<KsModifierForcefieldTrailComponent>();
        while (trailQuery.MoveNext(out var uid, out var trail))
            TickTrail((uid, trail));
    }
}

[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsModifierMobilitySystem))]
public sealed partial class KsModifierTeleportsComponent : Component, IKsMinigameModifierScaled, IKsMinigameModifierHazard
{
    [DataField]
    public float Value = 18f;

    [DataField, AutoPausedField]
    public TimeSpan NextTeleport;

    float IKsMinigameModifierScaled.ModifierValue { get => Value; set => Value = value; }
}

[RegisterComponent, Access(typeof(KsModifierMobilitySystem))]
public sealed partial class KsModifierForcefieldTrailComponent : Component, IKsMinigameModifierScaled, IKsMinigameModifierHazard
{
    [DataField]
    public float Value = 3f;

    [DataField]
    public EntProtoId Forcefield = "KsMinigameForcefield";

    [ViewVariables]
    public Vector2i? LastTile;

    [ViewVariables]
    public EntityUid? LastGrid;

    float IKsMinigameModifierScaled.ModifierValue { get => Value; set => Value = value; }
}

[RegisterComponent, Access(typeof(KsModifierMobilitySystem))]
public sealed partial class KsModifierParaplegicComponent : Component
{
    /// <summary>The wheelchair spawned for the body at startup.</summary>
    [ViewVariables]
    public EntityUid? Wheelchair;
}
