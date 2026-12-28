using Content.Shared._KS14.CCVar;
using Content.Shared.Physics;
using Content.Shared.Teleportation.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.ViewVariables;

namespace Content.Shared._KS14.Portal;

/// <summary>
///     Keeps view portals themselves in order: how wide their doorways are, the sensor that nominates travellers for
///         <see cref="KsPortalTravelSystem"/>, and whether the portals players make are view portals at all.
/// </summary>
public sealed partial class KsPortalViewSystem : EntitySystem
{
    /// <summary>
    ///     The id of the portal fixture whose contacts nominate travellers.
    /// </summary>
    public const string SensorFixtureId = "ksPortalSensor";

    /// <summary>
    ///     How far the sensor reaches past the doorway's ends, and to either side of it.
    /// </summary>
    private const float SensorMargin = 1.5f;

    /// <summary>
    ///     What a sensor made in code collides with, for portals that come without one, as
    ///         <see cref="MakePlayerPortal"/> ones do. The same as the view portal prototype's.
    /// </summary>
    private const int SensorLayer = (int)(CollisionGroup.Impassable | CollisionGroup.HighImpassable | CollisionGroup.MidImpassable);
    private const int SensorMask = (int)(CollisionGroup.Impassable | CollisionGroup.HighImpassable | CollisionGroup.MidImpassable |
                                         CollisionGroup.LowImpassable | CollisionGroup.BulletImpassable);

    [Dependency] private FixtureSystem _fixtureSystem = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private IViewVariablesManager _viewVariablesManager = default!;
    [Dependency] private LinkedEntitySystem _linkedEntitySystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private EntityQuery<KsPortalViewComponent> _viewQuery = default!;

    private bool _playerPortalViews;

    private readonly HashSet<EntityUid> _pendingSensorRefresh = [];
    private readonly List<EntityUid> _drainedSensorRefresh = [];

    public override void Initialize()
    {
        base.Initialize();

        // A sensor swapped in now is first found by the next tick's physics, and by no traveller of this one.
        UpdatesAfter.Add(typeof(SharedPhysicsSystem));
        UpdatesBefore.Add(typeof(KsPortalTravelSystem));

        // VV writes fields by reflection, past [Access], so Width is read-only in the VV window. This path is
        //      what vvwrite resolves instead of the field, and sends the edit through SetWidth.
        _viewVariablesManager.GetTypeHandler<KsPortalViewComponent>()
            .AddPath(
                nameof(KsPortalViewComponent.Width),
                (_, component) => component.Width,
                (uid, width, component) => SetWidth((uid, component), width));

        Subs.CVar(_configurationManager, KsCCVars.PortalPlayerViews, OnPlayerViewsChanged, true);
    }

    public override void Shutdown()
    {
        // The VV manager outlives this system, and its handler would keep it alive.
        _viewVariablesManager.GetTypeHandler<KsPortalViewComponent>().RemovePath(nameof(KsPortalViewComponent.Width));

        base.Shutdown();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_pendingSensorRefresh.Count == 0)
            return;

        _drainedSensorRefresh.Clear();
        _drainedSensorRefresh.AddRange(_pendingSensorRefresh);
        _pendingSensorRefresh.Clear();

        foreach (var portalUid in _drainedSensorRefresh)
        {
            if (_viewQuery.TryComp(portalUid, out var pendingView) && !TerminatingOrDeleted(portalUid))
                RefreshSensor((portalUid, pendingView));
        }
    }

    /// <summary>
    ///     Switches every player-made portal over at once, so the setting takes effect without new portals.
    /// </summary>
    private void OnPlayerViewsChanged(bool value)
    {
        _playerPortalViews = value;

        // Enabled is networked; the client is told rather than working it out.
        if (_netManager.IsClient)
            return;

        var query = AllEntityQuery<KsPortalViewComponent>();
        while (query.MoveNext(out var uid, out var viewComponent))
            ApplyPlayerViews((uid, viewComponent));
    }

    /// <summary>
    ///     Brings a player-made portal's <see cref="KsPortalViewComponent.Enabled"/> in line with
    ///         <see cref="KsCCVars.PortalPlayerViews"/>. Anything else is left alone.
    /// </summary>
    private void ApplyPlayerViews(Entity<KsPortalViewComponent> entity)
    {
        if (!entity.Comp.PlayerMade || entity.Comp.Enabled == _playerPortalViews)
            return;

        entity.Comp.Enabled = _playerPortalViews;
        Dirty(entity);
    }

    /// <summary>
    ///     Turns a portal a player has just made, such as one from the hand teleporter, into a view portal whose
    ///         doorway faces whoever uses it, while <see cref="KsCCVars.PortalPlayerViews"/> is on. Server only.
    /// </summary>
    public void MakePlayerPortal(EntityUid portalUid)
    {
        if (_netManager.IsClient || TerminatingOrDeleted(portalUid))
            return;

        var viewComponent = EnsureComp<KsPortalViewComponent>(portalUid);
        viewComponent.FacesViewer = true;
        viewComponent.PlayerMade = true;
        viewComponent.Enabled = _playerPortalViews;
        Dirty(portalUid, viewComponent);

        // Made after the portal was set up, so the sensor is made now rather than at map init.
        RefreshSensor((portalUid, viewComponent));
    }

    /// <summary>
    ///     Whether this portal carries entities through its doorway itself: it is enabled and leads to another
    ///         enabled view portal. The stock portal behaviour has to stand aside for such a portal, or touching
    ///         it would teleport an entity before it reached the doorway.
    /// </summary>
    public bool CarriesTravellers(EntityUid portalUid)
    {
        return _viewQuery.TryComp(portalUid, out var viewComponent)
               && viewComponent.Enabled
               && _linkedEntitySystem.GetLink(portalUid, out var destinationUid)
               && destinationUid != portalUid
               && _viewQuery.TryComp(destinationUid, out var destinationView)
               && destinationView.Enabled;
    }

    [SubscribeLocalEvent]
    private void OnViewMapInit(Entity<KsPortalViewComponent> entity, ref MapInitEvent args)
    {
        // Not resized in place: fixtures cannot safely be swapped while the entity is still being set up.
        _pendingSensorRefresh.Add(entity.Owner);

        if (_netManager.IsServer)
            ApplyPlayerViews(entity);
    }

    /// <summary>
    ///     Changes the length of a portal's doorway, resizing the sensor that nominates travellers to match.
    /// </summary>
    public void SetWidth(Entity<KsPortalViewComponent?> entity, float width)
    {
        if (!_viewQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) ||
            MathHelper.CloseTo(entity.Comp.Width, width))
            return;

        entity.Comp.Width = width;
        Dirty(entity.Owner, entity.Comp);

        RefreshSensor((entity.Owner, entity.Comp));
    }

    /// <summary>
    ///     Sizes the portal's sensor fixture to its <see cref="KsPortalViewComponent.Width"/>: the doorway plus
    ///         <see cref="SensorMargin"/> past each end, and the same to either side, or a circle reaching as far
    ///         for a doorway that faces whoever uses it. A portal without a sensor fixture is given one, if it has a
    ///         physics body to put it on. Server only: the fixtures reach the client by state, and it must not
    ///         build its own.
    /// </summary>
    private void RefreshSensor(Entity<KsPortalViewComponent> entity)
    {
        if (_netManager.IsClient)
            return;

        var fixture = _fixtureSystem.GetFixtureOrNull(entity.Owner, SensorFixtureId);
        if (fixture == null && !HasComp<PhysicsComponent>(entity.Owner))
            return;

        var desired = GetSensorBounds(entity.Comp.Width);
        var circular = entity.Comp.FacesViewer;

        if (fixture != null)
        {
            // Compared by extent, as the shape may be the prototype's box or the polygon this made before.
            var current = fixture.Shape.ComputeAABB(Robust.Shared.Physics.Transform.Empty, 0);
            var expectedTop = circular ? desired.Right : desired.Top;
            if ((fixture.Shape is PhysShapeCircle) == circular &&
                MathF.Abs(current.Right - desired.Right) < 0.05f &&
                MathF.Abs(current.Top - expectedTop) < 0.05f)
                return;
        }

        IPhysShape shape;
        if (circular)
        {
            shape = new PhysShapeCircle(desired.Right);
        }
        else
        {
            var polygonShape = new PolygonShape();
            polygonShape.SetAsBox(desired);
            shape = polygonShape;
        }

        var layer = fixture?.CollisionLayer ?? SensorLayer;
        var mask = fixture?.CollisionMask ?? SensorMask;
        var hard = fixture?.Hard ?? false;
        var density = fixture?.Density ?? 1f;

        // Destroying the body's last fixture switches its collision off, and the new one would not be
        //      found by anything until it is switched back on.
        var couldCollide = TryComp<PhysicsComponent>(entity.Owner, out var bodyComponent) && bodyComponent.CanCollide;

        if (fixture != null)
            _fixtureSystem.DestroyFixture(entity.Owner, SensorFixtureId, fixture);

        _fixtureSystem.TryCreateFixture(
            entity.Owner,
            shape,
            SensorFixtureId,
            density: density,
            hard: hard,
            collisionLayer: layer,
            collisionMask: mask);

        if (couldCollide)
            _physicsSystem.SetCanCollide(entity.Owner, true, body: bodyComponent);
    }

    /// <summary>
    ///     The sensor's bounds in the portal's frame for a doorway of the given width.
    /// </summary>
    public static Box2 GetSensorBounds(float width)
    {
        var halfExtent = width * 0.5f + SensorMargin;
        return new Box2(-halfExtent, -SensorMargin, halfExtent, SensorMargin);
    }
}
