using System.Numerics;
using Content.Shared._KS14.CCVar;
using Robust.Shared.Configuration;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._KS14.Weapons.Ranged.MovementSpread;

/// <summary>
///     Works out how much a shooter's movement widens their gun's spread (<see cref="KsMovementSpreadComponent"/>).
/// </summary>
public sealed partial class KsMovementSpreadSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<KsMovementSpreadComponent> _movementSpreadQuery = default!;

    private float _scale;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.GunMovementSpreadScale, value => _scale = MathF.Max(value, 0f), true);
    }

    /// <summary>
    ///     How much wider <paramref name="gun"/> shoots for the way <paramref name="shooterUid"/> is moving.
    /// </summary>
    /// <param name="aim">Which way it is aimed, on the map. Of any length.</param>
    public Angle GetSpread(Entity<KsMovementSpreadComponent?> gun, EntityUid shooterUid, Vector2 aim)
    {
        if (!_movementSpreadQuery.Resolve(gun.Owner, ref gun.Comp, logMissing: false) ||
            !EntityManager.TransformQuery.TryComp(shooterUid, out var transformComponent))
            return Angle.Zero;

        // Only movement over the floor counts: a flying shuttle does not spoil the aim of whoever stands on it.
        var velocity = _physicsSystem.GetMapLinearVelocity(shooterUid);
        if (transformComponent.GridUid is { } gridUid)
        {
            velocity -= _physicsSystem.GetMapLinearVelocity(_transformSystem.WithEntityId(transformComponent.Coordinates, gridUid));
        }

        return GetSpread(gun.Comp, velocity, aim) * (double)_scale;
    }

    /// <summary>
    ///     How much wider a gun with <paramref name="movementSpreadComponent"/> shoots at <paramref name="velocity"/>.
    /// </summary>
    public static Angle GetSpread(KsMovementSpreadComponent movementSpreadComponent, Vector2 velocity, Vector2 aim)
    {
        var speed = velocity.Length();
        var reach = aim.Length();
        if (speed <= 0.01f || reach <= 0f || movementSpreadComponent.FullSpeed <= 0f)
            return Angle.Zero;

        var amount = MathF.Min(speed / movementSpreadComponent.FullSpeed, 1f);
        var forward = Math.Clamp(Vector2.Dot(velocity / speed, aim / reach), -1f, 1f);
        var along = forward > 0f ? movementSpreadComponent.Toward : movementSpreadComponent.Away;

        // Weighed by the squares, which add up to 1: whichever way it goes, it is between the amounts either side of it.
        var share = (double)(forward * forward);
        var spread = along.Theta * share + movementSpreadComponent.Sideways.Theta * (1.0 - share);
        return double.IsFinite(spread) ? new Angle(spread * (double)amount) : Angle.Zero;
    }
}
