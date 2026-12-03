using System.Numerics;
using Content.Shared._KS14.CrewVehicle;
using Content.Shared._KS14.CrewVehicle.HitRecoil;
using Content.Shared._KS14.CrewVehicle.Interior;
using Content.Shared._KS14.CrewVehicle.View;
using Content.Shared.Camera;
using Content.Shared.Damage.Systems;

namespace Content.Server._KS14.CrewVehicle.HitRecoil;

/// <summary>
///     Kicks the camera of everyone inside a crew vehicle when its hull is hit, away from the source of the damage.
/// </summary>
/// <remarks>
///     Reacts to <see cref="DamageDealtEvent"/>, which carries what the hull finally took: a <c>Modify</c> event is not
///         a notification. Whoever looks out from a view seat has their eye on the hull, in world axes; whoever is in the
///         interior has it on the interior map, so the world direction is turned into that map's axes, as every other
///         mapping between the two is (<see cref="KsCrewVehicleInteriorTransform"/>), with the cabin's own turn.
/// </remarks>
public sealed partial class KsCrewVehicleHitRecoilSystem : EntitySystem
{
    [Dependency] private SharedCameraRecoilSystem _recoilSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<KsCrewVehicleOccupantComponent> _occupantQuery = default!;
    [Dependency] private EntityQuery<KsCrewVehicleInteriorComponent> _interiorQuery = default!;

    [SubscribeLocalEvent]
    private void OnDamageDealt(Entity<KsCrewVehicleHitRecoilComponent> entity, ref DamageDealtEvent args)
    {
        var damage = (float)args.Damage.GetTotal();
        if (damage <= 0f || damage < entity.Comp.MinDamage)
            return;

        var fraction = entity.Comp.SaturationDamage > 0f
            ? Math.Min(damage / entity.Comp.SaturationDamage, 1f)
            : 1f;
        var magnitude = entity.Comp.Scale * entity.Comp.MaxKick * fraction;
        if (magnitude <= 0f)
            return;

        var (hullPosition, hullRotation) = _transformSystem.GetWorldPositionRotation(entity.Owner);

        Vector2 worldDirection;
        if (TryGetSourcePosition(entity.Owner, args.Origin, out var sourcePosition)
            && (hullPosition - sourcePosition).LengthSquared() > 0.0001f)
        {
            worldDirection = Vector2.Normalize(hullPosition - sourcePosition);
        }
        else
        {
            worldDirection = -KsCrewVehicleHullFrame.Forward(hullRotation);
            magnitude *= entity.Comp.UnlocatedFactor;
        }

        var kick = worldDirection * magnitude;

        // Anyone looking out from a seat sees the world; they are also occupants, and must not be kicked twice.
        var viewerQuery = EntityQueryEnumerator<KsCrewVehicleViewerComponent>();
        while (viewerQuery.MoveNext(out var viewerUid, out var viewerComponent))
        {
            if (viewerComponent.Vehicle == entity.Owner)
                _recoilSystem.KickCamera(viewerUid, kick);
        }

        if (!_interiorQuery.TryComp(entity.Owner, out var interiorComponent))
            return;

        var interiorRotation = KsCrewVehicleHullFrame.GetCabinRotation(interiorComponent.CabinFront);
        var interiorKick = (interiorRotation - KsCrewVehicleInteriorTransform.GetInteriorWorldRotation(hullRotation))
            .RotateVec(kick);

        var occupantQuery = EntityQueryEnumerator<KsCrewVehicleOccupantComponent>();
        while (occupantQuery.MoveNext(out var occupantUid, out var occupantComponent))
        {
            if (occupantComponent.Vehicle != entity.Owner || HasComp<KsCrewVehicleViewerComponent>(occupantUid))
                continue;

            _recoilSystem.KickCamera(occupantUid, interiorKick);
        }
    }

    /// <summary>
    ///     Where the damage came from, in the hull's map. Someone shooting from inside another crew vehicle is where that
    ///         vehicle is. Nothing for no source, one on another map, or one inside the hull itself.
    /// </summary>
    private bool TryGetSourcePosition(EntityUid hullUid, EntityUid? originUid, out Vector2 position)
    {
        position = default;
        if (originUid is not { } origin || TerminatingOrDeleted(origin) || origin == hullUid)
            return false;

        if (_occupantQuery.TryComp(origin, out var occupantComponent))
        {
            if (occupantComponent.Vehicle == hullUid || TerminatingOrDeleted(occupantComponent.Vehicle))
                return false;

            origin = occupantComponent.Vehicle;
        }

        var hullTransform = Transform(hullUid);
        var originTransform = Transform(origin);
        if (originTransform.MapID != hullTransform.MapID)
            return false;

        position = _transformSystem.GetWorldPosition(originTransform);
        return true;
    }
}
