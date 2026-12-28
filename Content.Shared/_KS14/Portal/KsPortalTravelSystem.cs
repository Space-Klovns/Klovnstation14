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
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Portal;

/// <summary>
///     Carries entities through <see cref="KsPortalViewComponent"/> doorways without anybody noticing: when an
///         entity's centre crosses the doorway segment it is put just as far beyond the linked doorway, turned
///         by the difference of the two doorways' rotations, with no effect, sound or timeout.
/// </summary>
/// <remarks>
///     Candidates are nominated by the portal's sensor fixture (<see cref="KsPortalViewSystem.SensorFixtureId"/>) and tracked by a
///         <see cref="KsPortalTravellerComponent"/> that remembers, for every portal it is near, the side of
///         that portal's line the entity was last on.
///         Crossing is looked for after the physics step, from the side that changed and the position the
///         entity had one tick ago as the portal sees it, which is its position minus its velocity relative to
///         the portal times the tick. It runs in prediction as well, for entities the client predicts. The entity lands past the linked doorway by
///         exactly as far as it was past this one, and its side is set relative to that doorway, so it cannot
///         cross straight back.
///     A doorway that faces whoever uses it (<see cref="KsPortalViewComponent.FacesViewer"/>) has a line of its
///         own for each traveller, turned square to where that traveller first came near, and kept until it leaves.
///         Player-made portals are these, and while they carry entities the stock portal's touch-to-teleport
///         stands aside (<see cref="KsPortalViewSystem.CarriesTravellers"/>).
/// </remarks>
public sealed partial class KsPortalTravelSystem : EntitySystem
{
    /// <summary>
    ///     How far from the doorway, along and across it, an entity stays a candidate.
    /// </summary>
    private const float NearDistance = 3f;

    /// <summary>
    ///     How far from a <see cref="KsPortalViewComponent.FacesViewer"/> portal's centre an entity has to be before
    ///         its doorway can be turned to face it. Closer, as when a portal is opened under someone's feet,
    ///         there is no telling which way it should face, so nothing is crossed until the entity moves away.
    /// </summary>
    private const float MinimumFacingDistance = 0.2f;

    /// <summary>
    ///     A traveller's portals, copied out before they are looked at, since crossing one rewrites them.
    /// </summary>
    private readonly List<EntityUid> _travellerPortals = [];

    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private SharedJointSystem _jointSystem = default!;
    [Dependency] private PullingSystem _pullingSystem = default!;
    [Dependency] private KsPortalViewSystem _portalViewSystem = default!;
    [Dependency] private LinkedEntitySystem _linkedEntitySystem = default!;
    [Dependency] private SharedMoverController _moverController = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private EntityQuery<KsPortalViewComponent> _viewQuery = default!;
    [Dependency] private EntityQuery<TransformComponent> _transformQuery = default!;
    [Dependency] private EntityQuery<InputMoverComponent> _moverQuery = default!;
    [Dependency] private EntityQuery<PullableComponent> _pullableQuery = default!;
    [Dependency] private EntityQuery<PullerComponent> _pullerQuery = default!;
    [Dependency] private EntityQuery<ProjectileComponent> _projectileQuery = default!;

    [SubscribeLocalEvent]
    private void OnStartCollide(Entity<KsPortalViewComponent> entity, ref StartCollideEvent args)
    {
        if (args.OurFixtureId != KsPortalViewSystem.SensorFixtureId || args.OtherBody.BodyType == BodyType.Static)
            return;

        var travellerUid = args.OtherEntity;
        if (!_transformQuery.TryComp(travellerUid, out var travellerTransform) || travellerTransform.Anchored)
            return;

        var travellerComponent = EnsureComp<KsPortalTravellerComponent>(travellerUid);
        if (travellerComponent.Sides.ContainsKey(entity.Owner))
            return;

        // A doorway that faces whoever uses it is turned on the first look, in CheckPortal; until then the side
        //      is not known.
        travellerComponent.Sides[entity.Owner] = entity.Comp.FacesViewer ? 0 : GetSide(entity.Owner, travellerUid, doorwayRotation: null);
        Dirty(travellerUid, travellerComponent);
    }

    public override void Initialize()
    {
        base.Initialize();

        // The movement and physics of this tick have to be done before a crossing is looked for.
        UpdatesAfter.Add(typeof(SharedPhysicsSystem));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var tickSeconds = (float)_gameTiming.TickPeriod.TotalSeconds;

        var travellerEnumerator = EntityQueryEnumerator<KsPortalTravellerComponent, TransformComponent, PhysicsComponent>();
        while (travellerEnumerator.MoveNext(out var travellerUid, out var travellerComponent, out var travellerTransform, out var physicsComponent))
        {
            // The client only moves what it predicts; the rest arrives already placed by the server.
            if (_netManager.IsClient && !physicsComponent.Predict)
                continue;

            if (travellerTransform.Anchored)
            {
                RemCompDeferred<KsPortalTravellerComponent>(travellerUid);
                continue;
            }

            _travellerPortals.Clear();
            _travellerPortals.AddRange(travellerComponent.Sides.Keys);

            foreach (var portalUid in _travellerPortals)
            {
                if (CheckPortal((travellerUid, travellerComponent, travellerTransform, physicsComponent), portalUid, tickSeconds))
                    break; // Carried through: its portals were replaced by the one it came out of.
            }

            if (travellerComponent.Sides.Count == 0)
                RemCompDeferred<KsPortalTravellerComponent>(travellerUid);
        }
    }

    /// <summary>
    ///     Looks for the traveller crossing one portal's doorway since the last tick, and carries it through if it
    ///         has. Forgets the portal once the traveller is no longer near it.
    /// </summary>
    /// <returns>Whether the traveller was carried through.</returns>
    private bool CheckPortal(
        Entity<KsPortalTravellerComponent, TransformComponent, PhysicsComponent> traveller,
        EntityUid portalUid,
        float tickSeconds)
    {
        var travellerComponent = traveller.Comp1;

        if (!_viewQuery.TryComp(portalUid, out var viewComponent)
            || !_transformQuery.TryComp(portalUid, out var portalTransform)
            || portalTransform.MapID != traveller.Comp2.MapID)
        {
            ForgetPortal(traveller, portalUid);
            return false;
        }

        var (portalPosition, portalRotation) = _transformSystem.GetWorldPositionRotation(portalTransform);
        var travellerPosition = _transformSystem.GetWorldPosition(traveller.Comp2);

        // Still on the centre of a doorway that faces whoever uses it: there is no telling which way it faces yet.
        if (!TryGetDoorwayRotation(traveller, portalUid, viewComponent, portalPosition, portalRotation, travellerPosition, out var doorwayRotation))
            return false;

        var local = KsPortalTransform.ToPortalFrame(travellerPosition, portalPosition, doorwayRotation);
        var halfWidth = viewComponent.Width * 0.5f;

        if (MathF.Abs(local.Y) > NearDistance || MathF.Abs(local.X) > halfWidth + NearDistance)
        {
            ForgetPortal(traveller, portalUid);
            return false;
        }

        var side = Math.Sign(local.Y);
        var lastSide = travellerComponent.Sides[portalUid];
        if (side == 0 || side == lastSide)
            return false;

        if (lastSide != 0)
        {
            // The side changed. It only counts as a crossing when it happened through the doorway, between
            //      where the entity was a tick ago and where it is now, both as the portal sees them: a doorway on
            //      a moving shuttle can be the one that does the crossing.
            var relativeVelocity = GetVelocityRelativeTo(portalUid, (traveller.Owner, traveller.Comp2, traveller.Comp3));
            var localVelocity = (-doorwayRotation).RotateVec(relativeVelocity);
            var previous = local - localVelocity * tickSeconds;

            var withinDoorway = false;
            if (Math.Sign(previous.Y) != side)
            {
                var span = previous.Y - local.Y;
                var fraction = MathF.Abs(span) > float.Epsilon ? previous.Y / span : 0f;
                var crossingX = previous.X + fraction * (local.X - previous.X);
                withinDoorway = MathF.Abs(crossingX) <= halfWidth;
            }

            if (withinDoorway
                && viewComponent.Enabled
                && TryTravel(traveller, portalUid, portalPosition, portalRotation, doorwayRotation))
                return true;
        }

        // Around the doorway, or nowhere to go: just remember the new side.
        travellerComponent.Sides[portalUid] = side;
        Dirty(traveller.Owner, travellerComponent);
        return false;
    }

    /// <summary>
    ///     The rotation of the portal's doorway for this traveller: the portal's own, or, for a doorway that faces
    ///         whoever uses it, the one it was given when the traveller first came near enough to tell, which is
    ///         chosen here if it has not been yet.
    /// </summary>
    /// <returns>False while the traveller is too close to the centre of a facing doorway for it to face anywhere.</returns>
    private bool TryGetDoorwayRotation(
        Entity<KsPortalTravellerComponent, TransformComponent, PhysicsComponent> traveller,
        EntityUid portalUid,
        KsPortalViewComponent viewComponent,
        Vector2 portalPosition,
        Angle portalRotation,
        Vector2 travellerPosition,
        out Angle doorwayRotation)
    {
        doorwayRotation = portalRotation;
        if (!viewComponent.FacesViewer)
            return true;

        var travellerComponent = traveller.Comp1;
        if (travellerComponent.DoorwayRotations.TryGetValue(portalUid, out doorwayRotation))
            return true;

        var offset = travellerPosition - portalPosition;
        if (offset.Length() < MinimumFacingDistance)
            return false;

        // Square to the traveller, so its side is known (+1) and walking on in crosses the doorway.
        doorwayRotation = KsPortalTransform.GetFacingRotation(offset);
        travellerComponent.DoorwayRotations[portalUid] = doorwayRotation;
        travellerComponent.Sides[portalUid] = 0;
        Dirty(traveller.Owner, travellerComponent);
        return true;
    }

    private void ForgetPortal(Entity<KsPortalTravellerComponent> traveller, EntityUid portalUid)
    {
        var removedSide = traveller.Comp.Sides.Remove(portalUid);
        var removedRotation = traveller.Comp.DoorwayRotations.Remove(portalUid);

        if (removedSide || removedRotation)
            Dirty(traveller);
    }

    /// <summary>
    ///     Forgets a portal that is going away for everyone near it. Travellers name their portals over the network,
    ///         and a state made before their next look at it would name one that no longer exists.
    /// </summary>
    public void ForgetPortalEverywhere(EntityUid portalUid)
    {
        // Paused ones too: their state is sent all the same.
        var query = AllEntityQuery<KsPortalTravellerComponent>();
        while (query.MoveNext(out var travellerUid, out var travellerComponent))
            ForgetPortal((travellerUid, travellerComponent), portalUid);
    }

    /// <param name="portalRotation">The portal's own rotation, which is what where the traveller lands follows.</param>
    /// <param name="doorwayRotation">The rotation of the doorway it crossed, which differs for a facing doorway.</param>
    private bool TryTravel(
        Entity<KsPortalTravellerComponent, TransformComponent, PhysicsComponent> traveller,
        EntityUid portalUid,
        Vector2 portalPosition,
        Angle portalRotation,
        Angle doorwayRotation)
    {
        if (!_linkedEntitySystem.GetLink(portalUid, out var destinationUid)
            || destinationUid == portalUid
            || TerminatingOrDeleted(destinationUid.Value)
            || !_viewQuery.TryComp(destinationUid, out var destinationView)
            || !destinationView.Enabled
            || !_transformQuery.TryComp(destinationUid, out var destinationTransform)
            || destinationTransform.MapID == MapId.Nullspace)
            return false;

        // Entities that are parented to anything but the map or a grid (buckled, carried) are not ours to move.
        var travellerTransform = traveller.Comp2;
        if (travellerTransform.ParentUid != travellerTransform.MapUid && travellerTransform.ParentUid != travellerTransform.GridUid)
            return false;

        // A destination outside what the client has been sent cannot be predicted; the server will do it.
        if (_netManager.IsClient && (MetaData(destinationUid.Value).Flags & MetaDataFlags.Detached) != 0)
            return false;

        var (destinationPosition, destinationRotation) = _transformSystem.GetWorldPositionRotation(destinationTransform);
        var (travellerPosition, travellerRotation) = _transformSystem.GetWorldPositionRotation(travellerTransform);

        var relativeRotation = KsPortalTransform.GetRelativeRotation(portalRotation, destinationRotation);
        var newPosition = KsPortalTransform.MapPoint(travellerPosition, portalPosition, portalRotation, destinationPosition, destinationRotation);
        var newRotation = travellerRotation + relativeRotation;
        var movingTraveller = new Entity<TransformComponent, PhysicsComponent>(traveller.Owner, travellerTransform, traveller.Comp3);
        var newVelocity = relativeRotation.RotateVec(GetVelocityRelativeTo(portalUid, movingTraveller));

        // Pulls are broken before the move, as in the stock portal, so nothing is dragged or yanked across. A
        //      portal that keeps pulls on one map brings the other end through instead, once the traveller is across.
        var keepPulls = _viewQuery.TryComp(portalUid, out var sourceView)
                        && sourceView.KeepPulls
                        && destinationTransform.MapID == travellerTransform.MapID;

        // Only one partner is brought along: a traveller both pulled and pulling keeps the pull on itself and lets go
        //      of what it pulls, which would otherwise be left behind with the joint stretched across the map.
        EntityUid? pullPartner = null;
        Entity<PullableComponent>? keptPullable = null;

        if (_pullableQuery.TryComp(traveller.Owner, out var pullableComponent) && pullableComponent.BeingPulled)
        {
            if (keepPulls && pullableComponent.Puller is { } pullerUid)
            {
                pullPartner = pullerUid;
                keptPullable = (traveller.Owner, pullableComponent);
            }
            else
                _pullingSystem.TryStopPull(traveller.Owner, pullableComponent);
        }

        if (_pullerQuery.TryComp(traveller.Owner, out var pullerComponent)
            && pullerComponent.Pulling is { } pulledUid
            && _pullableQuery.TryComp(pulledUid, out var pulledComponent))
        {
            if (keepPulls && pullPartner == null)
            {
                pullPartner = pulledUid;
                keptPullable = (pulledUid, pulledComponent);
            }
            else
                _pullingSystem.TryStopPull(pulledUid, pulledComponent);
        }

        _jointSystem.RemoveJoint(traveller.Owner, SharedGrapplingGunSystem.GrapplingJoint);

        // Shot things should be able to hit whoever fired them once they have come out of a portal.
        if (_projectileQuery.TryComp(traveller.Owner, out var projectileComponent))
            projectileComponent.IgnoreShooter = false;

        var hadMover = _moverQuery.TryComp(traveller.Owner, out var moverComponent);
        var previousParentAngle = hadMover ? _moverController.GetParentGridAngle(moverComponent!) : Angle.Zero;

        _transformSystem.SetMapCoordinates((traveller.Owner, travellerTransform), new MapCoordinates(newPosition, destinationTransform.MapID));
        _transformSystem.SetWorldRotationNoLerp((traveller.Owner, travellerTransform), newRotation);
        SetVelocityRelativeTo(destinationUid.Value, movingTraveller, newVelocity);

        // The move and the turn happened without a lerp, but an entity that was already lerping would carry on
        //      from where it was a tick ago, across the map. Restart it from here: setting the position it
        //      already has through the lerping setter leaves nothing to lerp to.
        travellerTransform.ActivelyLerping = false;
        _transformSystem.SetLocalPositionRotation(traveller.Owner, travellerTransform.LocalPosition, travellerTransform.LocalRotation, travellerTransform);

        if (hadMover)
        {
            // Wish direction and camera both hang on the mover's parent angle. Turning it by the same amount as
            //      the entity keeps "up" going the same way on screen and the picture unchanged, whether or not
            //      the parent change of this move has just reset it.
            var correction = previousParentAngle + relativeRotation - _moverController.GetParentGridAngle(moverComponent!);
            moverComponent!.RelativeRotation += correction;
            moverComponent.TargetRelativeRotation += correction;
            Dirty(traveller.Owner, moverComponent);
        }

        // Every other portal it was near is behind it now. The one it came out of is watched from the side it
        //      came out on, so it cannot cross straight back. A facing doorway there is the one just crossed,
        //      carried over, so the traveller is past it rather than in front of a freshly turned one.
        traveller.Comp1.Sides.Clear();
        traveller.Comp1.DoorwayRotations.Clear();

        Angle? destinationDoorwayRotation = null;
        if (destinationView.FacesViewer)
        {
            destinationDoorwayRotation = doorwayRotation + relativeRotation;
            traveller.Comp1.DoorwayRotations[destinationUid.Value] = destinationDoorwayRotation.Value;
        }

        traveller.Comp1.Sides[destinationUid.Value] = GetSide(destinationUid.Value, traveller.Owner, destinationDoorwayRotation);
        Dirty(traveller.Owner, traveller.Comp1);

        // A partner that can't be brought (buckled, carried) lets go instead of being dragged across the map.
        if (pullPartner is { } partner
            && keptPullable is { } kept
            && !BringPullPartner(partner, traveller.Owner, portalUid, destinationUid.Value, destinationView, portalPosition, doorwayRotation, destinationPosition, relativeRotation))
        {
            _pullingSystem.TryStopPull(kept.Owner, kept.Comp);
        }

        var travelledEvent = new KsPortalTravelledEvent(relativeRotation);
        RaiseLocalEvent(traveller.Owner, ref travelledEvent);

        return true;
    }

    /// <summary>
    ///     Brings the other end of a kept pull through after the traveller: as far along the doorway as it was, and as
    ///         far past the destination as the traveller now is, so that it is through too and won't cross straight back.
    /// </summary>
    /// <returns>False if the partner is not the map's or a grid's to move, and stayed where it was.</returns>
    private bool BringPullPartner(
        EntityUid partnerUid,
        EntityUid travellerUid,
        EntityUid portalUid,
        EntityUid destinationUid,
        KsPortalViewComponent destinationView,
        Vector2 portalPosition,
        Angle doorwayRotation,
        Vector2 destinationPosition,
        Angle relativeRotation)
    {
        if (!_transformQuery.TryComp(partnerUid, out var partnerTransform)
            || partnerTransform.ParentUid != partnerTransform.MapUid && partnerTransform.ParentUid != partnerTransform.GridUid
            || !_transformQuery.TryComp(travellerUid, out var travellerTransform))
            return false;

        var (partnerPosition, partnerRotation) = _transformSystem.GetWorldPositionRotation(partnerTransform);
        var partnerLocal = KsPortalTransform.ToPortalFrame(partnerPosition, portalPosition, doorwayRotation);
        var destinationDoorway = doorwayRotation + relativeRotation;
        var travellerLocal = KsPortalTransform.ToPortalFrame(_transformSystem.GetWorldPosition(travellerTransform), destinationPosition, destinationDoorway);

        var newPosition = destinationPosition + destinationDoorway.RotateVec(new Vector2(partnerLocal.X, travellerLocal.Y));

        // Taken before the move, while it is still at the portal it came through.
        TryComp<PhysicsComponent>(partnerUid, out var partnerBody);
        var newVelocity = partnerBody == null
            ? Vector2.Zero
            : relativeRotation.RotateVec(GetVelocityRelativeTo(portalUid, (partnerUid, partnerTransform, partnerBody)));

        _transformSystem.SetMapCoordinates((partnerUid, partnerTransform), new MapCoordinates(newPosition, travellerTransform.MapID));
        _transformSystem.SetWorldRotationNoLerp((partnerUid, partnerTransform), partnerRotation + relativeRotation);

        if (partnerBody != null)
            SetVelocityRelativeTo(destinationUid, (partnerUid, partnerTransform, partnerBody), newVelocity);

        // As for the traveller: restart any lerp from here, rather than from across the map.
        partnerTransform.ActivelyLerping = false;
        _transformSystem.SetLocalPositionRotation(partnerUid, partnerTransform.LocalPosition, partnerTransform.LocalRotation, partnerTransform);

        // Whatever portals it was near are behind it; it is past the destination, as the traveller is. A facing
        //      destination keeps the doorway it was carried through, as the traveller's does.
        if (TryComp<KsPortalTravellerComponent>(partnerUid, out var partnerTraveller))
        {
            partnerTraveller.Sides.Clear();
            partnerTraveller.DoorwayRotations.Clear();

            if (destinationView.FacesViewer)
                partnerTraveller.DoorwayRotations[destinationUid] = destinationDoorway;

            partnerTraveller.Sides[destinationUid] = Math.Sign(travellerLocal.Y);
            Dirty(partnerUid, partnerTraveller);
        }

        return true;
    }

    /// <summary>
    ///     Which side of the portal's line the entity is on, as -1, 0 (on the line) or 1.
    /// </summary>
    /// <param name="doorwayRotation">The doorway's rotation, if not the portal's own.</param>
    private int GetSide(EntityUid portalUid, EntityUid travellerUid, Angle? doorwayRotation)
    {
        if (!_transformQuery.TryComp(portalUid, out var portalTransform)
            || !_transformQuery.TryComp(travellerUid, out var travellerTransform)
            || portalTransform.MapID != travellerTransform.MapID)
            return 0;

        var (portalPosition, portalRotation) = _transformSystem.GetWorldPositionRotation(portalTransform);
        var local = KsPortalTransform.ToPortalFrame(
            _transformSystem.GetWorldPosition(travellerTransform),
            portalPosition,
            doorwayRotation ?? portalRotation);

        return Math.Sign(local.Y);
    }
}
