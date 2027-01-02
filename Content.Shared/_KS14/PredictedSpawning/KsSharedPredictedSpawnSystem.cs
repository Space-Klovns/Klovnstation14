using System.Numerics;
using Content.Shared._KS14.Projectiles;
using Content.Shared._Trauma.Projectiles;
using Content.Shared.Damage;
using Content.Shared.Projectiles;
using Content.Shared.Random.Helpers;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using DependencyAttribute = Robust.Shared.IoC.DependencyAttribute;

namespace Content.Shared._KS14.PredictedSpawning;

/// <summary>
///     Predicted spawns of short-lived, purely cosmetic entities that move: sparks, and the projectiles of a
///         player's own shots. Two things set these apart from the engine's <c>PredictedSpawn*</c>:
///     <list type="bullet">
///         <item>
///             The spawned entity's physics is predicted, so a predicted spark or bullet actually flies on the
///                 client instead of hanging where it spawned.
///         </item>
///         <item>
///             <b>User mode</b>, when a <c>user</c> is given: the client of that user keeps <i>its own</i> copy for
///                 the copy's whole life, and the server's copy is hidden and inert on that client only. Everyone
///                 else sees the server's copy. This is the opposite of the engine's predicted spawn, where the
///                 client's copy is a stand-in deleted on every state reset and the server's replaces it - which
///                 for a fast projectile means a visible jump, since the server's copy is somewhere else (a
///                 lag-compensated shot, most of all). Everyone else interpolates the server's copy rather than
///                 predicting it, which would run it their whole lead ahead of where it was fired.
///         </item>
///     </list>
///
///     User mode has one hard requirement: <b>call it only from code that runs on that user's own predicted
///         path</b>, the code their client runs for their own input, such as a shot request. Anywhere else, the
///         server hides its copy from a client that never made one, and the user sees nothing at all. A spawn
///         that is only server-side, or that some other entity's action causes, passes no user.
///
///     Anything long-lived, or that gameplay reads (a fire, a foam blanket, an effect that has to agree with the
///         server), uses the engine's <c>PredictedSpawn*</c> instead: the kept copy never hears from the server
///         again, so it cannot follow anything the server does to the real one.
/// </summary>
/// <remarks>
///     How a kept copy works on the client: it starts as an ordinary engine predicted spawn, made in the first
///         prediction of the user's input; <see cref="KeepForUser"/> removes its <see cref="PredictedSpawnComponent"/>
///         so the state reset no longer deletes it. Each later re-prediction of that same input spawns a
///         throwaway again, which is made non-collidable and deleted at the end of its tick. The kept copy's
///         physics steps only on first-time-predicted ticks: the client re-predicts several ticks per frame, and
///         nothing rolls a client-only entity back between them, so stepping it on all of them would fly it that
///         many times too fast. And before each step it is put back where the last one left it, because the
///         client's transform lerp writes the rendered, interpolated position over the real one between ticks.
///
///     Whatever happens to a kept copy happens once, but not necessarily on a first-time-predicted tick: its
///         contacts are found by the next physics pass after its step, which is usually a re-predicted tick, so
///         its hit lands there. Gate its one-off effects on <see cref="IsFirstTimePredicted(EntityUid)"/>.
/// </remarks>
public abstract partial class KsSharedPredictedSpawnSystem : EntitySystem
{
    [Dependency] protected IGameTiming GameTiming = default!;
    [Dependency] protected SharedPhysicsSystem PhysicsSystem = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    /// <summary>
    ///     The entity whose predicted path is running, while a <see cref="BeginUserPrediction"/> scope is open.
    /// </summary>
    private EntityUid? _scopeUser;

    /// <summary>
    ///     Whether what is running is some user's own predicted input: a <see cref="BeginUserPrediction"/> scope is open.
    /// </summary>
    public bool InUserPrediction => _scopeUser != null;

    /// <summary>
    ///     Entities created while the scope is open. Only those can be a fresh spawn of the user's prediction; an
    ///         entity that already existed (an arrow taken from a quiver, say) has no client-side copy to keep.
    /// </summary>
    private readonly HashSet<EntityUid> _scopeSpawns = new();

    /// <summary>
    ///     How many user-mode spawns each user has had on <see cref="_shotCountTick"/>, for <see cref="TakeShotOrdinal"/>.
    /// </summary>
    private readonly Dictionary<EntityUid, int> _shotCounts = new();

    private GameTick _shotCountTick;

    public override void Initialize()
    {
        base.Initialize();

        EntityManager.EntityAdded += OnEntityAdded;
    }

    public override void Shutdown()
    {
        base.Shutdown();

        EntityManager.EntityAdded -= OnEntityAdded;
    }

    private void OnEntityAdded(Entity<MetaDataComponent> entity)
    {
        if (_scopeUser != null)
            _scopeSpawns.Add(entity.Owner);
    }

    /// <summary>
    ///     Opens a scope in which every projectile <see cref="Content.Shared.Weapons.Ranged.Systems.SharedGunSystem"/>
    ///         shoots, if it was spawned inside the scope, is a user-mode spawn of <paramref name="user"/>.
    ///         Open it around the handling of the user's own predicted request, and nowhere else (see the class docs).
    /// </summary>
    /// <param name="user">The entity the requesting session is attached to; null opens no scope.</param>
    public UserPredictionScope BeginUserPrediction(EntityUid? user)
    {
        var scope = new UserPredictionScope(this, _scopeUser);
        if (user != null)
            _scopeUser = user;

        return scope;
    }

    private void EndUserPrediction(EntityUid? previousUser)
    {
        _scopeUser = previousUser;
        if (_scopeUser == null)
            _scopeSpawns.Clear();
    }

    [SubscribeLocalEvent]
    private void OnPlayerShotProjectile(ref PlayerShotProjectileEvent args)
    {
        if (_scopeUser is { } user && _scopeSpawns.Contains(args.Projectile))
        {
            FlagPredicted(args.Projectile, user);
            return;
        }

        // One that already existed (an arrow): the user's client shot its networked copy, predicting it as it predicts
        //      every networked projectile it is the shooter of. Or, with no scope open, one only the server shot.
        SetNetworkedShotUser(args.Projectile, _scopeUser);
    }

    /// <summary>
    ///     <see cref="IGameTiming.IsFirstTimePredicted"/>, except that it is always true for a client's kept copy:
    ///         nothing about a kept copy is ever re-predicted, so whatever happens to it happens once, and whenever
    ///         it happens is its first time. Gate the one-off effects of something that can be a kept copy (its
    ///         impact effect, a camera kick) on this rather than on the timing.
    /// </summary>
    public bool IsFirstTimePredicted(EntityUid uid)
    {
        return GameTiming.IsFirstTimePredicted || IsKeptLocally(uid);
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> is this client's kept copy of a user-mode spawn. Never true on the server.
    /// </summary>
    public virtual bool IsKeptLocally(EntityUid uid) => false;

    /// <summary>
    ///     Whoever's client predicts what <paramref name="uid"/> hits next, and so plays it itself; null if none does. Null on a
    ///         client.
    /// </summary>
    public virtual EntityUid? GetHitPredictingUser(EntityUid uid) => null;

    /// <summary>
    ///     This client's id for the shot <paramref name="uid"/> is its kept copy of: what the server's hits of that shot
    ///         are matched to once they are told of (<see cref="KsPredictedSpawnImpactEvent"/>). Null for anything
    ///         that is not a kept copy, so always on the server.
    /// </summary>
    public virtual int? GetKeptShotId(EntityUid uid) => null;

    /// <summary>
    ///     A number the server's copy of a user's shot and that user's kept copy of it share, and no other shot of its tick:
    ///         made from the tick it was spawned on, and which of that tick's it is. Seeds what both roll
    ///         for the shot's hits (its blood stains, the loot of a rock it gathers), which land on different ticks on each.
    ///         Null for a shot no client keeps a copy of. Still the same once it is released: the kept copy may have rolled
    ///         its hits before it heard.
    /// </summary>
    /// <seealso cref="GetReflectionSeed"/>
    public virtual int? GetShotSeed(EntityUid uid)
    {
        return TryComp<KsPredictedSpawnComponent>(uid, out var predictedSpawnComponent) && predictedSpawnComponent is { PredictingUser: not null }
            ? MakeShotSeed(predictedSpawnComponent.SpawnTick, predictedSpawnComponent.ShotOrdinal)
            : null;
    }

    /// <summary>
    ///     <see cref="GetShotSeed"/> for whether, and which way, the shot is reflected. Another for each of its reflections, or
    ///         the same reflector would turn it away the same way every time it came back. Null once it is released: nothing
    ///         has to agree with the rolls after that.
    /// </summary>
    public int? GetReflectionSeed(EntityUid uid)
    {
        return TryComp<KsPredictedSpawnComponent>(uid, out var predictedSpawnComponent) &&
               !predictedSpawnComponent.Released &&
               GetShotSeed(uid) is { } shotSeed
            ? SharedRandomExtensions.HashCodeCombine(shotSeed, predictedSpawnComponent.Reflections)
            : null;
    }

    protected static int MakeShotSeed(GameTick spawnTick, int shotOrdinal)
    {
        return SharedRandomExtensions.HashCodeCombine((int)spawnTick.Value, shotOrdinal);
    }

    /// <summary>
    ///     The next <see cref="KsPredictedSpawnComponent.ShotOrdinal"/> of <paramref name="user"/>'s for this tick. Call it
    ///         once for each user-mode spawn: the server and the user's client run the same code for the same input, so
    ///         they count alike.
    /// </summary>
    protected int TakeShotOrdinal(EntityUid user)
    {
        if (_shotCountTick != GameTiming.CurTick)
        {
            _shotCountTick = GameTiming.CurTick;
            _shotCounts.Clear();
        }

        var shotOrdinal = _shotCounts.GetValueOrDefault(user);
        _shotCounts[user] = shotOrdinal + 1;
        return shotOrdinal;
    }

    /// <summary>
    ///     <c>PredictedQueueDel</c>, except that a client's kept copy deleted while a state is being applied goes at
    ///         the start of the next tick instead. Use it for anything that can be a kept copy and deletes itself
    ///         from a collision handler, as a projectile's hit does.
    /// </summary>
    /// <remarks>
    ///     The state reset raises collision events too (<c>PhysicsSystem.ResetContacts</c>), from a list of
    ///         contacts it gathered first. Queueing a client-side entity for deletion destroys its contacts at once,
    ///         and a kept copy is client-side, so its other contacts further down that list would go back to the
    ///         pool, cleared, before the reset reached them: <c>KeyNotFoundException: Entity 0 does not have a
    ///         component of type TransformComponent</c> in <c>UpdateIsTouching</c>.
    /// </remarks>
    public virtual void PredictedQueueDelDeferrable(EntityUid uid) => PredictedQueueDel(uid);

    /// <summary>
    ///     Whether a projectile's hit on <paramref name="target"/> plays its impact here. Call it once per hit. Always
    ///         true, except for a client's kept copy whose hit the server's copy already played (see
    ///         <see cref="KsPredictedSpawnImpactEvent"/>), so the shooter sees each hit once.
    /// </summary>
    public virtual bool ClaimImpact(EntityUid projectile, EntityUid target) => true;

    /// <summary>
    ///     Hands a user-mode spawn over to the server's copy: its user's client shows that one from then on, as everyone
    ///         else's does, and deletes its own. For when what becomes of it is the server's to say (it stays where it
    ///         hit), which a kept copy never hears. Does nothing to anything else, nor on a client.
    /// </summary>
    public virtual void ReleaseToServer(EntityUid uid)
    {
    }

    /// <summary>
    ///     Called as a projectile is turned away. A user-mode shot's reflection is its user's client's to show, once: on the
    ///         server this tells that client of it (<see cref="KsPredictedSpawnReflectedEvent"/>), and on that client it has
    ///         the kept copy's shown, unless it has been already.
    /// </summary>
    /// <param name="userUid">On the server, that user; everyone else is still to be shown it.</param>
    /// <returns>Whether it is a user-mode shot, so that nothing else may show its user the reflection.</returns>
    public virtual bool TryShareReflection(EntityUid projectileUid, EntityUid reflectorUid, SoundSpecifier? sound, out EntityUid? userUid)
    {
        userUid = null;
        return false;
    }

    /// <summary>
    ///     The kept copy flies on as the server's does, turned the same way (<see cref="GetReflectionSeed"/>); which leg of the
    ///         shot each is on is counted, for the user's client to find out if the two part here.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnProjectileReflected(Entity<KsPredictedSpawnComponent> entity, ref KsProjectileReflectedEvent args)
    {
        CountReflection(entity);
    }

    protected virtual void CountReflection(Entity<KsPredictedSpawnComponent> entity)
    {
        entity.Comp.Reflections++;
        Dirty(entity);
    }

    /// <summary>
    ///     Called when a projectile hits something. On the server, sends the hit's impact to every client that did not
    ///         predict it, and to the user of a user-mode projectile, whose client reconciles it with its kept copy's
    ///         (see <see cref="KsPredictedSpawnImpactEvent"/>).
    /// </summary>
    public virtual void OnProjectileHit(Entity<ProjectileComponent> projectile, EntityUid target, DamageSpecifier? damage, DamageSpecifier? rawDamage, Vector2 direction)
    {
    }

    /// <summary>
    ///     Spawns <paramref name="entityProtoId"/> as a predicted spawn whose physics is predicted too.
    /// </summary>
    /// <param name="user">
    ///     Makes this a user-mode spawn of that entity (see the class docs). Only from that user's own predicted path.
    /// </param>
    public EntityUid PredictedSpawn(string entityProtoId, ComponentRegistry? componentOverrides = null, bool doMapInit = false, EntityUid? user = null)
        => FlagPredicted(base.PredictedSpawn(entityProtoId, overrides: componentOverrides, doMapInit: doMapInit), user);

    /// <inheritdoc cref="PredictedSpawn(string, ComponentRegistry?, bool, EntityUid?)"/>
    public EntityUid PredictedSpawn(string entityProtoId, MapCoordinates coordinates, ComponentRegistry? componentOverrides = null, Angle rotation = default, EntityUid? user = null)
        => FlagPredicted(base.PredictedSpawn(entityProtoId, coordinates, overrides: componentOverrides, rotation: rotation), user);

    /// <inheritdoc cref="PredictedSpawn(string, ComponentRegistry?, bool, EntityUid?)"/>
    public EntityUid PredictedSpawnAttachedTo(string entityProtoId, EntityCoordinates coordinates, ComponentRegistry? componentOverrides = null, Angle rotation = default, EntityUid? user = null)
        => FlagPredicted(base.PredictedSpawnAttachedTo(entityProtoId, coordinates, overrides: componentOverrides, rotation: rotation), user);

    /// <summary>
    ///     Flags a just-spawned entity as predicted, predicting its physics, and makes it a user-mode spawn when
    ///         <paramref name="user"/> is given.
    /// </summary>
    /// <returns>The same <paramref name="uid"/>, so the spawn methods can be one-liners.</returns>
    private EntityUid FlagPredicted(EntityUid uid, EntityUid? user)
    {
        EnsureComp<KsPredictedSpawnComponent>(uid);
        if (_physicsQuery.HasComponent(uid))
            PhysicsSystem.UpdateIsPredicted(uid);

        if (user != null)
            KeepForUser(uid, user.Value);

        return uid;
    }

    /// <summary>
    ///     Makes a fresh predicted spawn a user-mode one: the server's copy is marked with its user, and that user's
    ///         client keeps its own.
    /// </summary>
    protected abstract void KeepForUser(EntityUid uid, EntityUid user);

    /// <summary>
    ///     Records whose client shot the networked copy of <paramref name="uid"/> itself; null for nobody's, which a later
    ///         shot of the same projectile can be. Does nothing on a client.
    /// </summary>
    protected virtual void SetNetworkedShotUser(EntityUid uid, EntityUid? user)
    {
    }

    /// <summary>
    ///     Marks the server's copy, so the user's client shows it again.
    /// </summary>
    protected void SetReleased(Entity<KsPredictedSpawnComponent> entity)
    {
        entity.Comp.Released = true;
        Dirty(entity);
    }

    /// <summary>
    ///     Marks the server's copy, so the user's client hides it.
    /// </summary>
    protected void SetPredictingUser(Entity<KsPredictedSpawnComponent> entity, EntityUid user)
    {
        entity.Comp.PredictingUser = user;
        entity.Comp.SpawnTick = GameTiming.CurTick;
        entity.Comp.ShotOrdinal = TakeShotOrdinal(user);
        Dirty(entity);
    }

    /// <summary>
    ///     Restores the previous scope when disposed. See <see cref="BeginUserPrediction"/>.
    /// </summary>
    public readonly struct UserPredictionScope : IDisposable
    {
        private readonly KsSharedPredictedSpawnSystem _system;
        private readonly EntityUid? _previousUser;

        internal UserPredictionScope(KsSharedPredictedSpawnSystem system, EntityUid? previousUser)
        {
            _system = system;
            _previousUser = previousUser;
        }

        public void Dispose()
        {
            _system.EndUserPrediction(_previousUser);
        }
    }
}
