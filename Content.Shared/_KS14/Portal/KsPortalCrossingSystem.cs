using System.Numerics;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Teleportation.Systems;
using Content.Shared.Weapons.Misc;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._KS14.Portal;

/// <summary>
///     Takes an entity from one doorway to the other, with its speed, its camera and what it pulls. Finding out that
///         it has crossed one is <see cref="KsPortalTravelSystem"/>'s part.
/// </summary>
public sealed partial class KsPortalCrossingSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private KsPortalTravelSystem _travelSystem = default!;
    [Dependency] private LinkedEntitySystem _linkedEntitySystem = default!;
    [Dependency] private PullingSystem _pullingSystem = default!;
    [Dependency] private SharedJointSystem _jointSystem = default!;
    [Dependency] private SharedMoverController _moverController = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<InputMoverComponent> _moverQuery = default!;
    [Dependency] private EntityQuery<KsPortalViewComponent> _viewQuery = default!;
    [Dependency] private EntityQuery<ProjectileComponent> _projectileQuery = default!;
    [Dependency] private EntityQuery<PullableComponent> _pullableQuery = default!;
    [Dependency] private EntityQuery<PullerComponent> _pullerQuery = default!;

    /// <summary>
    ///     A pull that is kept through a portal: the other end of it, and whichever of the two is being pulled.
    /// </summary>
    private readonly record struct KeptPull(EntityUid PartnerUid, Entity<PullableComponent> Pullable);

    /// <summary>
    ///     Carries a traveller that has crossed a portal's doorway out of the linked one, if that leads anywhere.
    /// </summary>
    /// <param name="portalRotation">The portal's own rotation, which is what where the traveller lands follows.</param>
    /// <param name="doorwayRotation">The rotation of the doorway it crossed, which differs for a facing doorway.</param>
    public bool TryCarry(
        Entity<KsPortalTravellerComponent, TransformComponent, PhysicsComponent> traveller,
        Entity<KsPortalViewComponent> portal,
        Vector2 portalPosition,
        Angle portalRotation,
        Angle doorwayRotation)
    {
        var travellerTransform = traveller.Comp2;

        // Entities that are parented to anything but the map or a grid (buckled, carried) are not ours to move.
        if (!TryGetDestination(portal.Owner, out var destination, out var destinationTransform) || !IsFree(travellerTransform))
            return false;

        // A destination outside what the client has been sent cannot be predicted; the server will do it.
        if (_netManager.IsClient && (MetaData(destination.Owner).Flags & MetaDataFlags.Detached) != 0)
            return false;

        var crossing = GetCrossing(portal, portalPosition, portalRotation, doorwayRotation, (destination.Owner, destination.Comp, destinationTransform));
        var relativeRotation = crossing.RelativeRotation;
        var (travellerPosition, travellerRotation) = _transformSystem.GetWorldPositionRotation(travellerTransform);
        var newPosition = KsPortalTransform.MapPoint(travellerPosition, portalPosition, portalRotation, crossing.DestinationPosition, crossing.DestinationRotation);
        var newVelocity = GetVelocityThrough(crossing, (traveller.Owner, travellerTransform, traveller.Comp3));

        // Pulls are broken before the move, as in the stock portal, so nothing is dragged or yanked across. A
        //      portal that keeps pulls on one map brings the other end through instead, once the traveller is across.
        var keepPulls = portal.Comp.KeepPulls && destinationTransform.MapID == travellerTransform.MapID;
        var keptPull = ReleasePulls(traveller.Owner, keepPulls);

        _jointSystem.RemoveJoint(traveller.Owner, SharedGrapplingGunSystem.GrapplingJoint);

        // Shot things should be able to hit whoever fired them once they have come out of a portal.
        if (_projectileQuery.TryComp(traveller.Owner, out var projectileComponent))
            projectileComponent.IgnoreShooter = false;

        var hadMover = _moverQuery.TryComp(traveller.Owner, out var moverComponent);
        var previousParentAngle = hadMover ? _moverController.GetParentGridAngle(moverComponent!) : Angle.Zero;

        PutThrough(crossing, (traveller.Owner, travellerTransform, traveller.Comp3), newPosition, travellerRotation + relativeRotation, newVelocity);

        if (hadMover)
            TurnCamera((traveller.Owner, moverComponent!), previousParentAngle + relativeRotation);

        Angle? watchedRotation = destination.Comp.FacesViewer ? crossing.DestinationDoorwayRotation : null;
        var side = _travelSystem.GetSide(destination.Owner, traveller.Owner, watchedRotation);
        _travelSystem.WatchOnly((traveller.Owner, traveller.Comp1), destination.Owner, watchedRotation, side);

        // A partner that can't be brought (buckled, carried) lets go instead of being dragged across the map.
        if (keptPull is { } kept && !BringPullPartner(crossing, kept.PartnerUid, travellerTransform))
            _pullingSystem.TryStopPull(kept.Pullable.Owner, kept.Pullable.Comp);

        var travelledEvent = new KsPortalTravelledEvent(relativeRotation);
        RaiseLocalEvent(traveller.Owner, ref travelledEvent);

        return true;
    }

    /// <summary>
    ///     The enabled view portal a portal is linked to, if it is somewhere an entity can be put.
    /// </summary>
    private bool TryGetDestination(EntityUid portalUid, out Entity<KsPortalViewComponent> destination, out TransformComponent destinationTransform)
    {
        destination = default;
        destinationTransform = default!;

        if (!_linkedEntitySystem.GetLink(portalUid, out var destinationUid)
            || destinationUid == portalUid
            || TerminatingOrDeleted(destinationUid.Value)
            || !_viewQuery.TryComp(destinationUid, out var destinationView)
            || !destinationView.Enabled
            || !EntityManager.TransformQuery.TryComp(destinationUid, out var transformComponent)
            || transformComponent.MapID == MapId.Nullspace)
            return false;

        destination = (destinationUid.Value, destinationView);
        destinationTransform = transformComponent;
        return true;
    }

    private KsPortalCrossing GetCrossing(
        Entity<KsPortalViewComponent> portal,
        Vector2 portalPosition,
        Angle portalRotation,
        Angle doorwayRotation,
        Entity<KsPortalViewComponent, TransformComponent> destination)
    {
        var (destinationPosition, destinationRotation) = _transformSystem.GetWorldPositionRotation(destination.Comp2);

        return new KsPortalCrossing(
            portal,
            portalPosition,
            portalRotation,
            doorwayRotation,
            (destination.Owner, destination.Comp1),
            destination.Comp2.MapID,
            destinationPosition,
            destinationRotation);
    }

    /// <summary>
    ///     Whether an entity is parented to its map or grid, rather than carried or held by something else.
    /// </summary>
    private static bool IsFree(TransformComponent transformComponent)
    {
        return transformComponent.ParentUid == transformComponent.MapUid || transformComponent.ParentUid == transformComponent.GridUid;
    }

    #region Moving

    /// <summary>
    ///     An entity's velocity as it comes out of the destination, relative to it. Taken before it is moved, while it
    ///         is still at the portal it goes into.
    /// </summary>
    private Vector2 GetVelocityThrough(KsPortalCrossing crossing, Entity<TransformComponent, PhysicsComponent> entity)
    {
        return crossing.RelativeRotation.RotateVec(_travelSystem.GetVelocityRelativeTo(crossing.Portal.Owner, entity));
    }

    /// <summary>
    ///     Puts an entity down on the far side at once, with nothing left of any lerp it was in.
    /// </summary>
    /// <param name="velocity">Relative to the destination. Unused for something without a body.</param>
    private void PutThrough(
        KsPortalCrossing crossing,
        Entity<TransformComponent, PhysicsComponent?> entity,
        Vector2 position,
        Angle rotation,
        Vector2 velocity)
    {
        var (uid, transformComponent, physicsComponent) = entity;

        _transformSystem.SetMapCoordinates((uid, transformComponent), new MapCoordinates(position, crossing.DestinationMapId));
        _transformSystem.SetWorldRotationNoLerp((uid, transformComponent), rotation);

        if (physicsComponent != null)
            SetVelocityRelativeTo(crossing.Destination.Owner, (uid, transformComponent, physicsComponent), velocity);

        // The move and the turn happened without a lerp, but an entity that was already lerping would carry on
        //      from where it was a tick ago, across the map. Restart it from here: setting the position it
        //      already has through the lerping setter leaves nothing to lerp to.
        transformComponent.ActivelyLerping = false;
        _transformSystem.SetLocalPositionRotation(uid, transformComponent.LocalPosition, transformComponent.LocalRotation, transformComponent);
    }

    /// <summary>
    ///     Gives an entity the velocity that looks like <paramref name="relativeVelocity"/> from a portal, whatever
    ///         either of them stands on. The entity has to be where it is going to be already.
    /// </summary>
    private void SetVelocityRelativeTo(EntityUid portalUid, Entity<TransformComponent, PhysicsComponent> entity, Vector2 relativeVelocity)
    {
        var change = relativeVelocity - _travelSystem.GetVelocityRelativeTo(portalUid, entity);
        _physicsSystem.SetLinearVelocity(entity.Owner, entity.Comp2.LinearVelocity + change, body: entity.Comp2);
    }

    /// <summary>
    ///     Turns a mover so that its parent angle is the one given. Wish direction and camera both hang on that angle;
    ///         turning it by the same amount as the entity keeps "up" going the same way on screen and the picture
    ///         unchanged, whether or not the parent change of the move has just reset it.
    /// </summary>
    private void TurnCamera(Entity<InputMoverComponent> mover, Angle parentAngle)
    {
        var correction = parentAngle - _moverController.GetParentGridAngle(mover.Comp);
        mover.Comp.RelativeRotation += correction;
        mover.Comp.TargetRelativeRotation += correction;
        Dirty(mover);
    }

    #endregion

    #region Pulls

    /// <summary>
    ///     Breaks the pulls an entity is part of, but for one if they are to be kept.
    /// </summary>
    /// <remarks>
    ///     Only one partner is brought along: a traveller both pulled and pulling keeps the pull on itself and lets go
    ///         of what it pulls, which would otherwise be left behind with the joint stretched across the map.
    /// </remarks>
    private KeptPull? ReleasePulls(EntityUid uid, bool keepPulls)
    {
        KeptPull? keptPull = null;

        if (_pullableQuery.TryComp(uid, out var pullableComponent) && pullableComponent.BeingPulled)
        {
            if (keepPulls && pullableComponent.Puller is { } pullerUid)
                keptPull = new KeptPull(pullerUid, (uid, pullableComponent));
            else
                _pullingSystem.TryStopPull(uid, pullableComponent);
        }

        if (_pullerQuery.TryComp(uid, out var pullerComponent)
            && pullerComponent.Pulling is { } pulledUid
            && _pullableQuery.TryComp(pulledUid, out var pulledComponent))
        {
            if (keepPulls && keptPull == null)
                keptPull = new KeptPull(pulledUid, (pulledUid, pulledComponent));
            else
                _pullingSystem.TryStopPull(pulledUid, pulledComponent);
        }

        return keptPull;
    }

    /// <summary>
    ///     Brings the other end of a kept pull through after the traveller: as far along the doorway as it was, and as
    ///         far past the destination as the traveller now is, so that it is through too and won't cross straight back.
    /// </summary>
    /// <returns>False if the partner is not the map's or a grid's to move, and stayed where it was.</returns>
    private bool BringPullPartner(KsPortalCrossing crossing, EntityUid partnerUid, TransformComponent travellerTransform)
    {
        if (!EntityManager.TransformQuery.TryComp(partnerUid, out var partnerTransform) || !IsFree(partnerTransform))
            return false;

        var destinationDoorway = crossing.DestinationDoorwayRotation;
        var (partnerPosition, partnerRotation) = _transformSystem.GetWorldPositionRotation(partnerTransform);
        var partnerLocal = KsPortalTransform.ToPortalFrame(partnerPosition, crossing.PortalPosition, crossing.DoorwayRotation);
        var travellerLocal = KsPortalTransform.ToPortalFrame(
            _transformSystem.GetWorldPosition(travellerTransform),
            crossing.DestinationPosition,
            destinationDoorway);

        var newPosition = crossing.DestinationPosition + destinationDoorway.RotateVec(new Vector2(partnerLocal.X, travellerLocal.Y));

        TryComp<PhysicsComponent>(partnerUid, out var partnerBody);
        var newVelocity = partnerBody == null
            ? Vector2.Zero
            : GetVelocityThrough(crossing, (partnerUid, partnerTransform, partnerBody));

        PutThrough(crossing, (partnerUid, partnerTransform, partnerBody), newPosition, partnerRotation + crossing.RelativeRotation, newVelocity);

        // It is past the destination, as the traveller is.
        if (TryComp<KsPortalTravellerComponent>(partnerUid, out var partnerTraveller))
        {
            Angle? watchedRotation = crossing.Destination.Comp.FacesViewer ? destinationDoorway : null;
            _travelSystem.WatchOnly((partnerUid, partnerTraveller), crossing.Destination.Owner, watchedRotation, Math.Sign(travellerLocal.Y));
        }

        return true;
    }

    #endregion
}
