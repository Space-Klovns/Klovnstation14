using System.Numerics;
using Content.Shared.Teleportation.Systems;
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
    [Dependency] private KsPortalCrossingSystem _crossingSystem = default!;
    [Dependency] private KsPortalViewSystem _portalViewSystem = default!;
    [Dependency] private LinkedEntitySystem _linkedEntitySystem = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private EntityQuery<KsPortalViewComponent> _viewQuery = default!;
    [Dependency] private EntityQuery<TransformComponent> _transformQuery = default!;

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

            if (PassedThroughDoorway(previous, local, halfWidth)
                && viewComponent.Enabled
                && _crossingSystem.TryCarry(traveller, (portalUid, viewComponent), portalPosition, portalRotation, doorwayRotation))
                return true;
        }

        // Around the doorway, or nowhere to go: just remember the new side.
        travellerComponent.Sides[portalUid] = side;
        Dirty(traveller.Owner, travellerComponent);
        return false;
    }

    /// <summary>
    ///     Whether a step from one spot to another, both in the doorway's frame, went over its line between its ends.
    /// </summary>
    private static bool PassedThroughDoorway(Vector2 previous, Vector2 current, float halfWidth)
    {
        if (Math.Sign(previous.Y) == Math.Sign(current.Y))
            return false;

        var span = previous.Y - current.Y;
        var fraction = MathF.Abs(span) > float.Epsilon ? previous.Y / span : 0f;
        var crossingX = previous.X + fraction * (current.X - previous.X);
        return MathF.Abs(crossingX) <= halfWidth;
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
    ///     Has a traveller that was just carried through watch the portal it came out of, and nothing else: every
    ///         other portal it was near is behind it now. It is watched from the side it came out on, so it cannot
    ///         cross straight back.
    /// </summary>
    /// <param name="doorwayRotation">
    ///     For a facing doorway, the one just crossed, carried over, so the traveller is past it rather than in front
    ///         of a freshly turned one. Null for any other.
    /// </param>
    public void WatchOnly(Entity<KsPortalTravellerComponent> traveller, EntityUid portalUid, Angle? doorwayRotation, int side)
    {
        traveller.Comp.Sides.Clear();
        traveller.Comp.DoorwayRotations.Clear();

        if (doorwayRotation != null)
            traveller.Comp.DoorwayRotations[portalUid] = doorwayRotation.Value;

        traveller.Comp.Sides[portalUid] = side;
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

    /// <summary>
    ///     Which side of the portal's line the entity is on, as -1, 0 (on the line) or 1.
    /// </summary>
    /// <param name="doorwayRotation">The doorway's rotation, if not the portal's own.</param>
    public int GetSide(EntityUid portalUid, EntityUid travellerUid, Angle? doorwayRotation)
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
