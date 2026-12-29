using System.Numerics;
using Content.Client._KS14.Particles;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.GroundEffect;
using Content.Shared._KS14.Particles;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using DependencyAttribute = Robust.Shared.IoC.DependencyAttribute;

namespace Content.Client._KS14.GroundEffect;

/// <summary>
///     Throws up the ground under every <see cref="KsGroundEffectEmitterComponent"/> as it moves: each frame, each
///         contact point that moved fast enough over a tile with a <see cref="KsGroundEffectPrototype"/> (or a puddle,
///         or deep water) emits particles along the stretch it covered, as many as the distance and speed say. Client
///         only, nothing networked: the transform is read as it is drawn.
/// </summary>
/// <remarks>
///     Built to cost nearly nothing for what doesn't emit. An entity that stands still costs a compare; one on another
///         map, off a grid, in the air or far from every view drawn last frame is turned away before any contact
///         maths. The tile is looked up only when a contact crosses into another, or every
///         <see cref="RetileInterval"/> for a puddle that came or went. Nothing allocates once an entity's emitters
///         exist. Particles go to one client-side emitter per entity and effect, parented to the entity so its
///         culling box rides with it; they live in the map frame, so the wake stays behind.
/// </remarks>
public sealed partial class KsGroundEffectSystem : EntitySystem
{
    /// <summary>
    ///     Metres a contact may move in one frame before it counts as a jump (a teleport, a correction) and emits
    ///         nothing.
    /// </summary>
    public const float MaxJump = 2f;

    /// <summary>
    ///     The most particles one contact emits in one frame.
    /// </summary>
    public const int PerFrameCap = 8;

    /// <summary>
    ///     Metres beyond a view's edge an entity still emits: its wake's reach, and its size.
    /// </summary>
    public const float ViewMargin = 4f;

    /// <summary>
    ///     Seconds, the time constant of the contacts' speed smoothing.
    /// </summary>
    public const float SpeedSmoothing = 0.1f;

    /// <summary>
    ///     Seconds without movement after which an entity counts as stopped. Longer than the gap between two network
    ///         states, in which a remote entity holds still.
    /// </summary>
    public const float StillTimeout = 0.25f;

    /// <summary>
    ///     Seconds between lookups of the effect under a contact that stays on one tile.
    /// </summary>
    public const float RetileInterval = 0.5f;

    /// <summary>
    ///     Seconds an emitter may go unfed, once its particles are gone, before it is deleted.
    /// </summary>
    public const float IdleLifetime = 5f;

    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private KsGroundEffectLookupSystem _lookupSystem = default!;
    [Dependency] private KsParticlesSystem _particlesSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<KsParticlesComponent> _particlesQuery = default!;
    [Dependency] private EntityQuery<KsParticleEmitterComponent> _particleEmitterQuery = default!;

    private bool _cull = true;

    /// <summary>
    ///     Particles emitted since the system started, for tests and VV.
    /// </summary>
    [ViewVariables]
    public long TotalEmitted { get; private set; }

    public override void Initialize()
    {
        base.Initialize();

        // Particles emitted this frame are stepped, bounded and drawn this frame.
        UpdatesBefore.Add(typeof(KsParticlesSystem));

        Subs.CVar(_configurationManager, KsCCVars.ParticlesGroundCull, value => _cull = value, true);
    }

    #region Lifecycle

    [SubscribeLocalEvent]
    private void OnEmitterStartup(Entity<KsGroundEffectEmitterComponent> entity, ref ComponentStartup args)
    {
        var state = EnsureComp<KsGroundEffectStateComponent>(entity.Owner);
        state.Contacts = new KsGroundContact[entity.Comp.ContactPoints.Count];
        state.Valid = false;
    }

    [SubscribeLocalEvent]
    private void OnEmitterShutdown(Entity<KsGroundEffectEmitterComponent> entity, ref ComponentShutdown args)
    {
        RemCompDeferred<KsGroundEffectStateComponent>(entity.Owner);
    }

    [SubscribeLocalEvent]
    private void OnStateShutdown(Entity<KsGroundEffectStateComponent> entity, ref ComponentShutdown args)
    {
        DeleteEmitters(entity.Comp);
    }

    [SubscribeLocalEvent]
    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (!KsGroundEffectLookupSystem.IsAffected(args))
            return;

        // Indices may now mean other effects: start every entity afresh.
        var query = AllEntityQuery<KsGroundEffectStateComponent>();
        while (query.MoveNext(out var state))
        {
            DeleteEmitters(state);
            state.Valid = false;
        }
    }

    private void DeleteEmitters(KsGroundEffectStateComponent state)
    {
        for (var i = 0; i < state.Emitters.Length; i++)
        {
            if (state.Emitters[i] is { } emitterUid && !TerminatingOrDeleted(emitterUid))
                QueueDel(emitterUid);

            state.Emitters[i] = null;
        }

        state.EmitterCount = 0;
    }

    #endregion

    #region Per frame

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (!_particlesSystem.Enabled || _particlesSystem.Density <= 0f)
            return;

        if (_lookupSystem.GetEffectCount() == 0)
            return;

        var query = EntityQueryEnumerator<KsGroundEffectStateComponent, KsGroundEffectEmitterComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var state, out var emitterComponent, out var transformComponent))
        {
            UpdateEntity((uid, state, emitterComponent, transformComponent), frameTime);
        }
    }

    private void UpdateEntity(Entity<KsGroundEffectStateComponent, KsGroundEffectEmitterComponent, TransformComponent> entity, float frameTime)
    {
        var (uid, state, emitterComponent, transformComponent) = entity;

        if (state.EmitterCount > 0)
            AgeEmitters(state, frameTime);

        if (!ResolveGround(state, transformComponent, out var gridUid) ||
            !TryTakeMovement(state, transformComponent, frameTime, out var elapsed))
            return;

        // Flying, thrown or jumping: nothing touches the ground.
        var inAir = _physicsQuery.TryComp(uid, out var physicsComponent) && physicsComponent.BodyStatus == BodyStatus.InAir;
        if (inAir || !_gridQuery.TryComp(gridUid, out var gridComponent))
        {
            InvalidateContacts(state);
            return;
        }

        var (gridPosition, gridRotation) = _transformSystem.GetWorldPositionRotation(gridUid);
        var (gridSin, gridCos) = MathF.SinCos((float)gridRotation.Theta);
        var movement = new Movement(
            uid,
            state,
            (gridUid, gridComponent),
            gridPosition,
            gridSin,
            gridCos,
            elapsed,
            emitterComponent.MinSpeed,
            _particlesSystem.Density * emitterComponent.Amount);

        // Coming into view starts afresh rather than emitting everything since it left.
        if (_cull && !IsInView(transformComponent.MapID, movement.ToWorld(transformComponent.LocalPosition)))
        {
            InvalidateContacts(state);
            return;
        }

        var points = emitterComponent.ContactPoints;
        if (state.Contacts.Length != points.Count)
            state.Contacts = new KsGroundContact[points.Count];

        var (sin, cos) = MathF.SinCos((float)transformComponent.LocalRotation.Theta);
        for (var i = 0; i < points.Count; i++)
        {
            UpdateContact(movement, ref state.Contacts[i], transformComponent.LocalPosition + Rotate(points[i], sin, cos));
        }
    }

    /// <summary>
    ///     The grid an entity stands on, if it stood in the same place last frame: on another map or parent it starts
    ///         afresh.
    /// </summary>
    /// <remarks>
    ///     Notes the map and parent it is on now, and clears its emitters if the map changed.
    /// </remarks>
    private bool ResolveGround(KsGroundEffectStateComponent state, TransformComponent transformComponent, out EntityUid gridUid)
    {
        gridUid = transformComponent.GridUid ?? EntityUid.Invalid;

        // Another map (a z-level, an interior, back from out of view) or another parent: start again there. World
        //      particles left on the old map would show at the same coordinates on the new one.
        if (transformComponent.MapID != state.PrevMap || transformComponent.ParentUid != state.PrevParent)
        {
            if (transformComponent.MapID != state.PrevMap)
                ClearEmitters(state);

            state.PrevMap = transformComponent.MapID;
            state.PrevParent = transformComponent.ParentUid;
            state.Valid = false;
            return false;
        }

        // Standing on a grid, not in space, a container, a seat or someone's hands.
        if (transformComponent.GridUid == null || gridUid != transformComponent.ParentUid)
        {
            state.Valid = false;
            return false;
        }

        return true;
    }

    /// <summary>
    ///     Whether the entity moved or turned since the last call, and notes where it is now. Forgets the contacts' speeds
    ///         once it has stood still for <see cref="StillTimeout"/>.
    /// </summary>
    /// <param name="elapsed">Seconds the movement took: since the last change, which for a remote entity is the last
    ///         network state.</param>
    private static bool TryTakeMovement(KsGroundEffectStateComponent state, TransformComponent transformComponent, float frameTime, out float elapsed)
    {
        state.SinceMoved += frameTime;
        elapsed = MathF.Min(state.SinceMoved, StillTimeout);

        if (state.Valid && transformComponent.LocalPosition == state.PrevLocalPosition && transformComponent.LocalRotation == state.PrevLocalRotation)
        {
            if (!state.Settled && state.SinceMoved > StillTimeout)
                Settle(state);

            return false;
        }

        // What the contacts hold is from before it left the ground, or another grid's.
        if (!state.Valid)
            InvalidateContacts(state);

        state.SinceMoved = 0f;
        state.Settled = false;
        state.PrevLocalPosition = transformComponent.LocalPosition;
        state.PrevLocalRotation = transformComponent.LocalRotation;
        state.Valid = true;
        return true;
    }

    private static void Settle(KsGroundEffectStateComponent state)
    {
        state.Settled = true;
        for (var i = 0; i < state.Contacts.Length; i++)
        {
            state.Contacts[i].Speed = 0f;
            state.Contacts[i].Accumulator = 0f;
        }
    }

    private bool IsInView(MapId mapId, Vector2 worldPosition)
    {
        return KsGroundEffectMath.IsInAnyView(
            _particlesSystem.RecordedViews,
            _particlesSystem.RecordedViewCount,
            _particlesSystem.RecordedViewsOverflowed,
            mapId,
            worldPosition,
            ViewMargin);
    }

    /// <summary>
    ///     Moves one contact point to <paramref name="local"/> in the grid's frame, and emits along the way.
    /// </summary>
    private void UpdateContact(in Movement movement, ref KsGroundContact contact, Vector2 local)
    {
        if (!contact.Valid)
        {
            contact = new KsGroundContact
            {
                Valid = true,
                PrevLocal = local,
                Effect = -1,
                Tile = new Vector2i(int.MinValue, int.MinValue),
            };
            return;
        }

        var distance = (local - contact.PrevLocal).Length();
        if (distance > MaxJump)
        {
            contact.PrevLocal = local;
            contact.Speed = 0f;
            contact.Accumulator = 0f;
            return;
        }

        contact.Speed = KsGroundEffectMath.SmoothSpeed(contact.Speed, distance / movement.Elapsed, movement.Elapsed, SpeedSmoothing);
        UpdateContactEffect(movement, ref contact, local);

        if (_lookupSystem.TryGetEffect(contact.Effect, out var effect))
            EmitAlong(movement, ref contact, effect, local, distance);
        else
            contact.Accumulator = 0f;

        contact.PrevLocal = local;
    }

    /// <summary>
    ///     Looks up what a contact is on, when it enters a tile and every <see cref="RetileInterval"/> on the same one.
    /// </summary>
    private void UpdateContactEffect(in Movement movement, ref KsGroundContact contact, Vector2 local)
    {
        var tileSize = (float)movement.Grid.Comp.TileSize;
        var tile = new Vector2i((int)MathF.Floor(local.X / tileSize), (int)MathF.Floor(local.Y / tileSize));

        contact.RetileTimer -= movement.Elapsed;
        if (tile == contact.Tile && contact.RetileTimer > 0f)
            return;

        contact.Tile = tile;
        contact.RetileTimer = RetileInterval;
        contact.Effect = _lookupSystem.ResolveEffect(movement.Grid, tile, out contact.Tint);
    }

    /// <summary>
    ///     Emits what a contact owes for the stretch from where it was to <paramref name="local"/>.
    /// </summary>
    private void EmitAlong(in Movement movement, ref KsGroundContact contact, KsGroundEffectPrototype effect, Vector2 local, float distance)
    {
        var minSpeed = effect.IgnoreEmitterMinSpeed ? effect.MinSpeed : MathF.Max(effect.MinSpeed, movement.MinSpeed);
        var perMetre = KsGroundEffectMath.Density(effect.PerMetre, minSpeed, effect.FullSpeed, effect.SlowFactor, contact.Speed) * movement.Density;
        var count = KsGroundEffectMath.TakeEmitCount(ref contact.Accumulator, perMetre, distance, PerFrameCap);

        if (count <= 0 || ResolveEmitter(movement.Uid, movement.State, contact.Effect, effect) is not { } emitter)
            return;

        var inherited = movement.ToWorldDirection((local - contact.PrevLocal) * (-effect.Throw / movement.Elapsed));
        var speedScale = KsGroundEffectMath.ThrowSpeedScale(contact.Speed, effect.FullSpeed);
        TotalEmitted += _particlesSystem.Emit(emitter,
            movement.ToWorld(contact.PrevLocal),
            movement.ToWorld(local),
            inherited,
            speedScale,
            contact.Tint,
            count);
        movement.State.IdleTime[contact.Effect] = 0f;
    }

    /// <summary>
    ///     What an entity's contact points share for one frame's movement.
    /// </summary>
    /// <param name="Elapsed">Seconds the movement took.</param>
    /// <param name="MinSpeed">The entity's own least speed to throw anything up at.</param>
    /// <param name="Density">Multiplies every effect's particles per metre.</param>
    private readonly record struct Movement(
        EntityUid Uid,
        KsGroundEffectStateComponent State,
        Entity<MapGridComponent> Grid,
        Vector2 GridPosition,
        float GridSin,
        float GridCos,
        float Elapsed,
        float MinSpeed,
        float Density)
    {
        public Vector2 ToWorld(Vector2 local) => GridPosition + ToWorldDirection(local);

        public Vector2 ToWorldDirection(Vector2 local) => Rotate(local, GridSin, GridCos);
    }

    private static Vector2 Rotate(Vector2 vector, float sin, float cos)
    {
        return new Vector2(vector.X * cos - vector.Y * sin, vector.X * sin + vector.Y * cos);
    }

    private static void InvalidateContacts(KsGroundEffectStateComponent state)
    {
        for (var i = 0; i < state.Contacts.Length; i++)
        {
            state.Contacts[i].Valid = false;
        }
    }

    /// <summary>
    ///     The entity's emitter for an effect, spawned the first time it is needed.
    /// </summary>
    private Entity<KsParticlesComponent, KsParticleEmitterComponent>? ResolveEmitter(EntityUid uid, KsGroundEffectStateComponent state, short effectIndex, KsGroundEffectPrototype effect)
    {
        var effectCount = _lookupSystem.GetEffectCount();
        if (state.Emitters.Length != effectCount)
        {
            Array.Resize(ref state.Emitters, effectCount);
            Array.Resize(ref state.IdleTime, effectCount);
        }

        if (state.Emitters[effectIndex] is { } existingUid)
        {
            if (_particlesQuery.TryComp(existingUid, out var existingParticles) &&
                _particleEmitterQuery.TryComp(existingUid, out var existingEmitter))
                return (existingUid, existingParticles, existingEmitter);

            // Deleted from outside.
            state.Emitters[effectIndex] = null;
            state.EmitterCount--;
        }

        if (_particlesSystem.SpawnLocal(effect.Particles, new EntityCoordinates(uid, Vector2.Zero), once: true) is not { } emitterUid)
            return null;

        state.Emitters[effectIndex] = emitterUid;
        state.IdleTime[effectIndex] = 0f;
        state.EmitterCount++;

        if (!_particlesQuery.TryComp(emitterUid, out var particlesComponent) ||
            !_particleEmitterQuery.TryComp(emitterUid, out var emitterComponent))
            return null;

        return (emitterUid, particlesComponent, emitterComponent);
    }

    /// <summary>
    ///     Deletes emitters unfed for <see cref="IdleLifetime"/> whose particles are all gone.
    /// </summary>
    private void AgeEmitters(KsGroundEffectStateComponent state, float frameTime)
    {
        for (var i = 0; i < state.Emitters.Length; i++)
        {
            if (state.Emitters[i] is not { } emitterUid)
                continue;

            state.IdleTime[i] += frameTime;
            if (state.IdleTime[i] < IdleLifetime ||
                _particleEmitterQuery.TryComp(emitterUid, out var emitterComponent) && emitterComponent.Alive > 0)
                continue;

            if (!TerminatingOrDeleted(emitterUid))
                QueueDel(emitterUid);

            state.Emitters[i] = null;
            state.EmitterCount--;
        }
    }

    private void ClearEmitters(KsGroundEffectStateComponent state)
    {
        for (var i = 0; i < state.Emitters.Length; i++)
        {
            if (state.Emitters[i] is { } emitterUid)
                _particlesSystem.Clear(emitterUid);
        }
    }

    #endregion
}
