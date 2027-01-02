using System.Numerics;
using Content.Shared._KS14.Portal;
using Content.Shared.Teleportation.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;

namespace Content.Server._KS14.Portal.Shuffle;

/// <summary>
///     Somewhere a player sees from, and how much further than usual they see from there.
/// </summary>
public readonly record struct KsPortalEye(MapCoordinates Coordinates, float Scale);

/// <summary>
///     Tells whether a change to a doorway's link could be noticed: where players see from, and which doorways
///         have something on the move by them.
/// </summary>
public sealed partial class KsPortalQuietSystem : EntitySystem
{
    /// <summary>
    ///     A body by a doorway faster than this is on its way somewhere. One lying there must not hold the link
    ///         for good.
    /// </summary>
    private const float MovingSpeed = 0.1f;

    [Dependency] private ISharedPlayerManager _playerManager = default!;
    [Dependency] private LinkedEntitySystem _linkedEntitySystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<EyeComponent> _eyeQuery = default!;

    /// <summary>
    ///     Every place any player sees from, on every map, ghosts' and admins' included.
    /// </summary>
    /// <param name="crossingLead">
    ///     An eye this near a portal is listed at the linked portal too, which its owner may be at in a moment.
    /// </param>
    public List<KsPortalEye> GatherEyes(float crossingLead)
    {
        var eyes = new List<KsPortalEye>();
        var streamingViewers = GatherStreamingViewers();
        foreach (var session in _playerManager.Sessions)
        {
            if (session.AttachedEntity is { } attachedUid)
                AddEyes(attachedUid, eyes);

            foreach (var viewUid in session.ViewSubscriptions)
            {
                if (!streamingViewers.Contains(viewUid))
                    AddEyes(viewUid, eyes);
            }
        }

        AddEyesAboutToCross(eyes, crossingLead);
        return eyes;
    }

    /// <summary>
    ///     The portals that something moving is near enough to cross.
    /// </summary>
    public HashSet<EntityUid> GatherMovingPortals()
    {
        var portals = new HashSet<EntityUid>();
        var query = EntityQueryEnumerator<KsPortalTravellerComponent, PhysicsComponent>();
        while (query.MoveNext(out var travellerComponent, out var physicsComponent))
        {
            if (physicsComponent.LinearVelocity.LengthSquared() > MovingSpeed * MovingSpeed)
                portals.UnionWith(travellerComponent.Sides.Keys);
        }

        return portals;
    }

    public bool IsQuiet(EntityUid doorwayUid, float margin, List<KsPortalEye> eyes, HashSet<EntityUid> movingPortals)
    {
        if (movingPortals.Contains(doorwayUid))
            return false;

        var coordinates = _transformSystem.GetMapCoordinates(doorwayUid);
        foreach (var eye in eyes)
        {
            if (IsWithin(eye, coordinates, margin * eye.Scale))
                return false;
        }

        return true;
    }

    private static bool IsWithin(KsPortalEye eye, MapCoordinates coordinates, float distance)
    {
        return eye.Coordinates.MapId == coordinates.MapId
               && Vector2.Distance(eye.Coordinates.Position, coordinates.Position) <= distance;
    }

    /// <summary>
    ///     The viewers that are only there for <see cref="KsPortalPvsSystem"/> to send someone near a portal what
    ///         is around the linked one. Counting those as eyes would leave hardly any doorway quiet.
    /// </summary>
    private HashSet<EntityUid> GatherStreamingViewers()
    {
        var viewers = new HashSet<EntityUid>();
        var query = AllEntityQuery<KsPortalViewSubscriptionsComponent>();
        while (query.MoveNext(out var subscriptionsComponent))
            viewers.Add(subscriptionsComponent.ViewerUid);

        return viewers;
    }

    /// <summary>
    ///     Adds where an entity that a player sees through is looking from: itself, what its eye follows, and
    ///         either of those moved by its eye's offset.
    /// </summary>
    private void AddEyes(EntityUid uid, List<KsPortalEye> eyes)
    {
        if (TerminatingOrDeleted(uid))
            return;

        if (!_eyeQuery.TryComp(uid, out var eyeComponent))
        {
            eyes.Add(new KsPortalEye(_transformSystem.GetMapCoordinates(uid), 1f));
            return;
        }

        var scale = MathF.Max(1f, MathF.Max(eyeComponent.PvsScale, MathF.Max(eyeComponent.Zoom.X, eyeComponent.Zoom.Y)));
        AddEye(uid, eyeComponent.Offset, scale, eyes);

        if (eyeComponent.Target is { } targetUid && !TerminatingOrDeleted(targetUid))
            AddEye(targetUid, eyeComponent.Offset, scale, eyes);
    }

    private void AddEye(EntityUid uid, Vector2 offset, float scale, List<KsPortalEye> eyes)
    {
        var coordinates = _transformSystem.GetMapCoordinates(uid);
        eyes.Add(new KsPortalEye(coordinates, scale));

        if (offset != Vector2.Zero)
            eyes.Add(new KsPortalEye(coordinates.Offset(offset), scale));
    }

    private void AddEyesAboutToCross(List<KsPortalEye> eyes, float crossingLead)
    {
        // One step only: the eyes added here are not looked at again.
        var count = eyes.Count;
        var query = EntityQueryEnumerator<KsPortalViewComponent>();
        while (query.MoveNext(out var portalUid, out var viewComponent))
        {
            if (!viewComponent.Enabled
                || !_linkedEntitySystem.GetLink(portalUid, out var linkedUid)
                || TerminatingOrDeleted(linkedUid.Value))
                continue;

            var coordinates = _transformSystem.GetMapCoordinates(portalUid);
            for (var i = 0; i < count; i++)
            {
                if (IsWithin(eyes[i], coordinates, crossingLead))
                    eyes.Add(new KsPortalEye(_transformSystem.GetMapCoordinates(linkedUid.Value), eyes[i].Scale));
            }
        }
    }
}
