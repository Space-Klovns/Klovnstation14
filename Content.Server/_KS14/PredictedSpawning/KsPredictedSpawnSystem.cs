using System.Numerics;
using Content.Shared._KS14.PredictedSpawning;
using Content.Shared.Damage;
using Content.Shared.Projectiles;
using Robust.Shared.Audio;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;

namespace Content.Server._KS14.PredictedSpawning;

/// <inheritdoc/>
public sealed partial class KsPredictedSpawnSystem : KsSharedPredictedSpawnSystem
{
    [Dependency] private EntityQuery<KsPredictedSpawnComponent> _predictedSpawnQuery = default!;
    [Dependency] private EntityQuery<KsNetworkedShotComponent> _networkedShotQuery = default!;
    [Dependency] private EntityQuery<ProjectileComponent> _projectileQuery = default!;

    /// <summary>
    ///     Projectiles a hit of this tick left spent but not deleted, for <see cref="ReleaseSpent"/>.
    /// </summary>
    private readonly List<EntityUid> _spentProjectiles = new();

    public override void Initialize()
    {
        base.Initialize();

        // Once the tick's hits have all been dealt with.
        UpdatesAfter.Add(typeof(SharedPhysicsSystem));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        ReleaseSpent();
    }

    /// <summary>
    ///     Releases the projectiles that are there to stay: stuck in what they hit, or lying by it, to be moved, picked up or
    ///         burnt out by the server alone. Not decided as they hit, since what handles the hit after can have them go on
    ///         (a plasma cutter's bolt is not spent by rock it gathers).
    /// </summary>
    private void ReleaseSpent()
    {
        foreach (var projectileUid in _spentProjectiles)
        {
            if (_projectileQuery.TryComp(projectileUid, out var projectileComponent) && projectileComponent.ProjectileSpent)
                ReleaseToServer(projectileUid);
        }

        _spentProjectiles.Clear();
    }

    protected override void KeepForUser(EntityUid uid, EntityUid user)
    {
        SetPredictingUser((uid, EnsureComp<KsPredictedSpawnComponent>(uid)), user);
    }

    protected override void SetNetworkedShotUser(EntityUid uid, EntityUid? user)
    {
        if (user is { } predictingUser)
            EnsureComp<KsNetworkedShotComponent>(uid).PredictingUser = predictingUser;
        else
            RemComp<KsNetworkedShotComponent>(uid);
    }

    public override EntityUid? GetHitPredictingUser(EntityUid uid)
    {
        // Released, it is the server's alone.
        if (_predictedSpawnQuery.TryComp(uid, out var predictedSpawnComponent) && predictedSpawnComponent.PredictingUser is { } user)
            return predictedSpawnComponent.Released ? null : user;

        return GetNetworkedShotUser(uid);
    }

    /// <summary>
    ///     Whose client predicts a networked projectile (an arrow) to its hit: that of whoever shot it, which predicts none it
    ///         is not the shooter of (PredictedProjectileSystem on the client): a mech's, or one reflected since, is sent to
    ///         it as to anyone, and so is a shot only the server made.
    /// </summary>
    private EntityUid? GetNetworkedShotUser(EntityUid uid)
    {
        return _networkedShotQuery.TryComp(uid, out var networkedShotComponent) &&
               TryComp<ProjectileComponent>(uid, out var projectileComponent) &&
               networkedShotComponent.PredictingUser == projectileComponent.Shooter
            ? networkedShotComponent.PredictingUser
            : null;
    }

    public override void ReleaseToServer(EntityUid uid)
    {
        if (_predictedSpawnQuery.TryComp(uid, out var predictedSpawnComponent) &&
            predictedSpawnComponent is { PredictingUser: not null, Released: false })
            SetReleased((uid, predictedSpawnComponent));
    }

    public override bool TryShareReflection(EntityUid projectileUid, EntityUid reflectorUid, SoundSpecifier? sound, out EntityUid? userUid)
    {
        userUid = null;
        if (!_predictedSpawnQuery.TryComp(projectileUid, out var predictedSpawnComponent) ||
            predictedSpawnComponent is not { PredictingUser: { } predictingUid, Released: false })
            return false;

        userUid = predictingUid;
        RaiseNetworkEvent(new KsPredictedSpawnReflectedEvent
            {
                Projectile = GetNetEntity(projectileUid),
                Prototype = MetaData(projectileUid).EntityPrototype?.ID,
                SpawnTick = predictedSpawnComponent.SpawnTick,
                ShotOrdinal = predictedSpawnComponent.ShotOrdinal,
                Reflection = predictedSpawnComponent.Reflections + 1,
                Reflector = GetNetEntity(reflectorUid),
                Sound = sound,
            },
            predictingUid);
        return true;
    }

    public override void OnProjectileHit(Entity<ProjectileComponent> projectile, EntityUid target, DamageSpecifier? damage, DamageSpecifier? rawDamage, Vector2 direction)
    {
        _predictedSpawnQuery.TryComp(projectile.Owner, out var predictedSpawnComponent);
        var released = predictedSpawnComponent is { Released: true };

        // A new instance per send: a queued network event is not serialised at once.
        KsPredictedSpawnImpactEvent MakeEvent(bool toPredictingUser) => new()
        {
            Projectile = GetNetEntity(projectile.Owner),
            Target = Deleted(target) ? NetEntity.Invalid : GetNetEntity(target), // the hit can have deleted it
            Coordinates = GetNetCoordinates(Transform(projectile.Owner).Coordinates),
            ImpactEffect = projectile.Comp.ImpactEffect,
            SoundHit = projectile.Comp.SoundHit,
            ForceSound = projectile.Comp.ForceSound,
            Damage = damage,
            RawDamage = rawDamage,
            Direction = direction,
            ToPredictingUser = toPredictingUser,
            Released = released,
            Reflections = predictedSpawnComponent?.Reflections ?? 0,
        };

        // The one client that predicted this shot, if any: it played the hit itself, or reconciles it with its own copy.
        EntityUid? predictingUser = null;
        if (predictedSpawnComponent?.PredictingUser is { } keptByUser)
        {
            // Released or not: one released and spent on the tick it was spawned is never sent, and this is all that tells
            //      the user's client that its own copy is done with.
            predictingUser = keptByUser;

            // Not recorded for replays: a replay shows the server's copy hitting, as everyone else sees it.
            var userEvent = MakeEvent(toPredictingUser: true);
            userEvent.Prototype = MetaData(projectile.Owner).EntityPrototype?.ID;
            userEvent.SpawnTick = predictedSpawnComponent.SpawnTick;
            userEvent.ShotOrdinal = predictedSpawnComponent.ShotOrdinal;
            RaiseNetworkEvent(userEvent, keptByUser);
        }
        else
        {
            predictingUser = GetNetworkedShotUser(projectile);
        }

        // Everyone else interpolates the server's copy rather than predicting it, so nothing plays its hit for them.
        var filter = Filter.Pvs(projectile.Owner, entityManager: EntityManager);
        if (predictingUser is { } excludedUser)
            filter.RemoveWhereAttachedEntity(attachedUid => attachedUid == excludedUser);

        RaiseNetworkEvent(MakeEvent(toPredictingUser: false), filter);

        if (projectile.Comp is { ProjectileSpent: true, DeleteOnCollide: false })
            _spentProjectiles.Add(projectile.Owner);
    }
}
