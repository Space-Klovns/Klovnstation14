using System.Numerics;
using Content.Shared._KS14.PredictedSpawning;
using Content.Shared.Damage;
using Content.Shared.Projectiles;
using Robust.Shared.Player;

namespace Content.Server._KS14.PredictedSpawning;

/// <inheritdoc/>
public sealed partial class KsPredictedSpawnSystem : KsSharedPredictedSpawnSystem
{
    [Dependency] private EntityQuery<KsPredictedSpawnComponent> _predictedSpawnQuery = default!;
    [Dependency] private EntityQuery<KsNetworkedShotComponent> _networkedShotQuery = default!;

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

    public override void OnProjectileHit(Entity<ProjectileComponent> projectile, EntityUid target, DamageSpecifier? damage, DamageSpecifier? rawDamage, Vector2 direction)
    {
        // A new instance per send: a queued network event is not serialised at once.
        KsPredictedSpawnImpactEvent MakeEvent(bool toPredictingUser) => new()
        {
            Projectile = GetNetEntity(projectile.Owner),
            Target = GetNetEntity(target),
            Coordinates = GetNetCoordinates(Transform(projectile.Owner).Coordinates),
            ImpactEffect = projectile.Comp.ImpactEffect,
            SoundHit = projectile.Comp.SoundHit,
            ForceSound = projectile.Comp.ForceSound,
            Damage = damage,
            RawDamage = rawDamage,
            Direction = direction,
            ToPredictingUser = toPredictingUser,
        };

        // The one client that predicted this shot, if any: it played the hit itself, or reconciles it with its own.
        EntityUid? predictingUser = null;
        if (_predictedSpawnQuery.TryComp(projectile.Owner, out var predictedSpawnComponent) &&
            predictedSpawnComponent.PredictingUser is { } keptByUser)
        {
            predictingUser = keptByUser;

            // Not recorded for replays: a replay shows the server's copy hitting, as everyone else sees it.
            var userEvent = MakeEvent(toPredictingUser: true);
            userEvent.Prototype = MetaData(projectile.Owner).EntityPrototype?.ID;
            userEvent.SpawnTick = predictedSpawnComponent.SpawnTick;
            userEvent.ShotOrdinal = predictedSpawnComponent.ShotOrdinal;
            RaiseNetworkEvent(userEvent, keptByUser);
        }
        else if (_networkedShotQuery.TryComp(projectile.Owner, out var networkedShotComponent) &&
                 networkedShotComponent.PredictingUser == projectile.Comp.Shooter)
        {
            // A networked projectile (an arrow) its shooter's client shot itself, and so predicts to its hit. It predicts
            //      none it is not the shooter of (PredictedProjectileSystem on the client): a mech's, or one reflected
            //      since, is sent to it as to anyone, and so is a shot only the server made.
            predictingUser = networkedShotComponent.PredictingUser;
        }

        // Everyone else interpolates the server's copy rather than predicting it, so nothing plays its hit for them.
        var filter = Filter.Pvs(projectile.Owner, entityManager: EntityManager);
        if (predictingUser is { } excludedUser)
            filter.RemoveWhereAttachedEntity(attachedUid => attachedUid == excludedUser);

        RaiseNetworkEvent(MakeEvent(toPredictingUser: false), filter);
    }
}
