using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared._KS14.Minigames.Modifiers;
using Content.Shared.Mobs.Systems;
using Content.Shared.Traits.Assorted;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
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
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private KsModifierArenaTilesSystem _arenaTiles = default!;

    private static readonly SoundSpecifier TeleportDeparture = new SoundPathSpecifier("/Audio/Effects/teleport_departure.ogg");
    private static readonly SoundSpecifier TeleportArrival = new SoundPathSpecifier("/Audio/Effects/teleport_arrival.ogg");
    private static readonly EntProtoId Wheelchair = "VehicleWheelchair";

    #region Teleports

    [SubscribeLocalEvent]
    private void OnTeleportStartup(Entity<KsModifierTeleportsComponent> ent, ref ComponentStartup args)
        => ent.Comp.NextTeleport = _gameTiming.CurTime + Interval(ent.Comp.Value);

    private void TickTeleport(EntityUid uid, KsModifierTeleportsComponent teleport, TimeSpan now)
    {
        if (now < teleport.NextTeleport || _mobState.IsDead(uid))
            return;

        // A buckled body (Paraplegic's wheelchair) stays put rather than abandoning its strap.
        if (TryComp<BuckleComponent>(uid, out var buckle) && buckle.Buckled)
            return;

        var transform = Transform(uid);
        if (!_arenaTiles.TryPickFreeTile(transform.MapUid, out var destination))
            return;

        _audio.PlayPvs(TeleportDeparture, transform.Coordinates);
        _transform.SetCoordinates(uid, destination);
        _audio.PlayPvs(TeleportArrival, destination);

        teleport.NextTeleport = now + Interval(teleport.Value);
    }

    private TimeSpan Interval(float value)
        => TimeSpan.FromSeconds(value * _random.NextFloat(0.5f, 1.5f));

    #endregion

    #region Forcefield trail

    private void TickTrail(EntityUid uid, KsModifierForcefieldTrailComponent trail)
    {
        var transform = Transform(uid);
        if (transform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var gridComp))
            return;

        var tile = _map.LocalToTile(gridUid, gridComp, transform.Coordinates);
        if (trail.LastGrid == gridUid && trail.LastTile == tile)
            return;

        // Only the tile just left gets a field, so nobody is trapped in their own.
        if (trail.LastGrid is { } lastGrid && trail.LastTile is { } lastTile)
            SpawnTrail(lastGrid, lastTile, trail);

        trail.LastGrid = gridUid;
        trail.LastTile = tile;
    }

    private void SpawnTrail(EntityUid grid, Vector2i tile, KsModifierForcefieldTrailComponent trail)
    {
        if (HasForcefield(grid, tile, trail.Forcefield))
            return;

        var coordinates = _map.ToCoordinates(grid, tile);
        var forcefield = Spawn(trail.Forcefield, coordinates);
        EnsureComp<TimedDespawnComponent>(forcefield).Lifetime = trail.Value;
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
        _buckle.TryBuckle(ent.Owner, ent.Owner, chair, popup: false);
    }

    #endregion

    public override void Update(float frameTime)
    {
        var now = _gameTiming.CurTime;

        var teleportQuery = EntityQueryEnumerator<KsModifierTeleportsComponent>();
        while (teleportQuery.MoveNext(out var uid, out var teleport))
            TickTeleport(uid, teleport, now);

        var trailQuery = EntityQueryEnumerator<KsModifierForcefieldTrailComponent>();
        while (trailQuery.MoveNext(out var uid, out var trail))
            TickTrail(uid, trail);
    }
}

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class KsModifierTeleportsComponent : Component, IKsMinigameModifierScaled
{
    [DataField]
    public float Value = 18f;

    [DataField, AutoPausedField]
    public TimeSpan NextTeleport;

    float IKsMinigameModifierScaled.ModifierValue { get => Value; set => Value = value; }
}

[RegisterComponent]
public sealed partial class KsModifierForcefieldTrailComponent : Component, IKsMinigameModifierScaled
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

[RegisterComponent]
public sealed partial class KsModifierParaplegicComponent : Component;
