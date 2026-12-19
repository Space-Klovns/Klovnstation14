using System.Numerics;
using Content.Client._KS14.Graphics;
using Content.Client._KS14.NightVision;
using Content.Client.Viewport;
using Content.Shared._KS14.IoC;
using Content.Shared._KS14.LaserSight;
using Content.Shared._KS14.LockOn;
using Content.Shared.Physics;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Client._KS14.LaserSight;

/// <summary>
///     One laser beam, resolved for this frame. Shared by the world pass and the emissive pass so each entity is
///         only raycast once per frame.
/// </summary>
public readonly record struct KsLaserSegment(
    EntityUid Source,
    MapId MapId,
    Vector2 Origin,
    Angle Rotation,
    float Length,
    Color Color,
    float Width,
    float GlowWidth,
    float GlowAlpha,
    float Intensity,
    float MaxLength,
    float FadeStart,
    bool Infrared);

/// <summary>
///     Resolves every visible laser sight once per frame and registers the overlays that draw them.
/// </summary>
public sealed partial class KsLaserSightOverlaySystem : EntitySystem
{
    /// <summary>
    ///     A cached raycast is reused for at most this long, because doors and walls can change under a still beam.
    /// </summary>
    private static readonly TimeSpan RaycastReuseTime = TimeSpan.FromSeconds(0.1);

    /// <summary>
    ///     A cached raycast is reused while the origin moved less than this (metres)...
    /// </summary>
    private const float RaycastReuseOriginEpsilon = 0.02f;

    /// <summary>
    ///     ...and the direction vector differs by less than this.
    /// </summary>
    private const float RaycastReuseDirectionEpsilon = 0.005f;

    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private SystemCollectionHookManager _systemCollectionHookManager = default!;
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private EntityQuery<KsTargetLockOnComponent> _lockOnQuery = default!;
    [Dependency] private EntityQuery<KsLaserSightClientStateComponent> _clientStateQuery = default!;

    private readonly List<KsLaserSegment> _segments = [];

    /// <summary>
    ///     Whether the viewer's night vision effect is working, as last announced by
    ///         <see cref="PhosphorNightVisionEffectChangedEvent"/>.
    /// </summary>
    private bool _viewerSeesInfrared;

    /// <summary>
    ///     The beams to draw this frame, on the eye's map and every other map (z-level) near the eye's x/y.
    /// </summary>
    public IReadOnlyList<KsLaserSegment> Segments => _segments;

    public override void Initialize()
    {
        base.Initialize();

        // The night vision effect comes on or goes off in that system's FrameUpdate; this frame's beams follow it.
        UpdatesAfter.Add(typeof(PhosphorNightVisionSystem));

        _systemCollectionHookManager.HookAction(OnDependenciesReady);
    }

    private void OnDependenciesReady(IDependencyCollection dependencyCollection)
    {
        var worldOverlay = new KsLaserSightOverlay();
        dependencyCollection.InjectDependencies(worldOverlay, oneOff: true);
        _overlayManager.AddOverlay(worldOverlay);

        var infraredOverlay = new KsLaserSightInfraredOverlay();
        dependencyCollection.InjectDependencies(infraredOverlay, oneOff: true);
        _overlayManager.AddOverlay(infraredOverlay);

        var emissiveOverlay = new KsLaserSightEmissiveOverlay();
        dependencyCollection.InjectDependencies(emissiveOverlay, oneOff: true);
        _overlayManager.AddOverlay(emissiveOverlay);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlayManager.RemoveOverlay<KsLaserSightOverlay>();
        _overlayManager.RemoveOverlay<KsLaserSightInfraredOverlay>();
        _overlayManager.KsRemoveAndDisposeOverlay<KsLaserSightEmissiveOverlay>();
    }

    /// <summary>
    ///     Whether any beam is on <paramref name="mapId"/>. The z-level renderer runs every overlay once per level map
    ///         with that map's depth-scaled eye, so each overlay draws only the segments of the map it was called for.
    /// </summary>
    public bool HasSegmentsOn(MapId mapId, bool? infrared = null)
    {
        for (var i = 0; i < _segments.Count; i++)
        {
            if (_segments[i].MapId == mapId && (infrared == null || _segments[i].Infrared == infrared))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether this client's viewer sees infrared beams: their night vision effect is working, not just switched
    ///         on, so not while the goggles are still being put on or are coming off
    ///         (<see cref="PhosphorNightVisionSystem.EffectActive"/>).
    /// </summary>
    public bool ViewerSeesInfrared()
    {
        return _viewerSeesInfrared;
    }

    [SubscribeLocalEvent]
    private void OnNightVisionEffectChanged(ref PhosphorNightVisionEffectChangedEvent args)
    {
        _viewerSeesInfrared = args.Active;
    }

    /// <summary>
    ///     Whether the main viewport looks through <paramref name="eye"/>. <see cref="IEyeManager.GetWorldViewbounds"/>
    ///         maps the viewport's corners through the viewport's eye and then rotates them by the current eye's
    ///         rotation, so it is only right while the two are the same eye. They are not for the frame the player is
    ///         put into another body (back from an admin ghost, say): the attach has changed the current eye, but the
    ///         viewport is only given it in <c>ViewportUIController.FrameUpdate</c>, after the entity systems' frame
    ///         update. Two eyes turned far enough apart make a box whose left is past its right, a debug assertion.
    /// </summary>
    private bool MainViewportShows(IEye eye)
    {
        return _eyeManager.MainViewport is not ScalingViewport scalingViewport || scalingViewport.Eye == eye;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        _segments.Clear();

        var eye = _eyeManager.CurrentEye;
        var eyeMapId = eye.Position.MapId;
        if (eyeMapId == MapId.Nullspace)
            return;

        // Lasers on other z-level maps sit at the same x/y as the eye, so the main eye's x/y bounds serve them too.
        Box2? viewBounds = null;
        if (MainViewportShows(eye))
            viewBounds = _eyeManager.GetWorldViewport();
        var curTime = _gameTiming.CurTime;
        var seesInfrared = ViewerSeesInfrared();

        var enumerator = EntityQueryEnumerator<KsLaserSightComponent, TransformComponent>();
        while (enumerator.MoveNext(out var uid, out var laserComponent, out var transformComponent))
        {
            // Any map: a z-level pass draws other levels' maps, at the same x/y as the eye.
            if (!laserComponent.Enabled)
                continue;

            if (laserComponent.Color.A <= 0f)
                continue;

            if (laserComponent.Infrared && !seesInfrared)
                continue;

            if (laserComponent.BlinkWhileLocking
                && _lockOnQuery.TryComp(uid, out var lockOnComponent)
                && lockOnComponent.Target != null
                && curTime < lockOnComponent.LockEndTime)
            {
                // Square wave, on for the first half of each period.
                var phase = (float)(curTime.TotalSeconds * laserComponent.BlinkFrequency);
                if (phase - MathF.Floor(phase) >= 0.5f)
                    continue;
            }

            var (worldPosition, worldRotation) = _transformSystem.GetWorldPositionRotation(transformComponent);
            var origin = KsLaserSightMath.GetOrigin(worldPosition, worldRotation, laserComponent.Offset);

            // The beam cannot reach the screen unless its origin is within MaxLength of the view.
            if (viewBounds is { } bounds && !bounds.Enlarged(laserComponent.MaxLength).Contains(origin))
                continue;

            var beamRotation = worldRotation + laserComponent.AngleOffset;
            var length = laserComponent.MaxLength;

            if (laserComponent.StopAtObstacles && length > 0f)
            {
                var direction = KsLaserSightMath.GetDirection(worldRotation, laserComponent.AngleOffset);
                length = ResolveLength(
                    uid,
                    transformComponent.MapID,
                    origin,
                    direction,
                    laserComponent.MaxLength,
                    curTime);
            }

            if (length <= 0f)
                continue;

            _segments.Add(new KsLaserSegment(
                uid,
                transformComponent.MapID,
                origin,
                beamRotation,
                length,
                laserComponent.Color,
                laserComponent.Width,
                laserComponent.GlowWidth,
                laserComponent.GlowAlpha,
                laserComponent.Intensity,
                laserComponent.MaxLength,
                laserComponent.FadeStart,
                laserComponent.Infrared));
        }
    }

    /// <summary>
    ///     The beam length cut by the nearest obstacle, reusing the entity's cached raycast while it is still good.
    /// </summary>
    private float ResolveLength(
        EntityUid uid,
        MapId mapId,
        Vector2 origin,
        Vector2 direction,
        float maxLength,
        TimeSpan curTime)
    {
        if (!_clientStateQuery.TryComp(uid, out var stateComponent))
            stateComponent = AddComp<KsLaserSightClientStateComponent>(uid);

        if (stateComponent.Valid
            && stateComponent.MapId == mapId
            && stateComponent.MaxLength == maxLength
            && curTime - stateComponent.ResolvedAt < RaycastReuseTime
            && Vector2.DistanceSquared(stateComponent.Origin, origin) < RaycastReuseOriginEpsilon * RaycastReuseOriginEpsilon
            && Vector2.DistanceSquared(stateComponent.Direction, direction) < RaycastReuseDirectionEpsilon * RaycastReuseDirectionEpsilon)
        {
            return stateComponent.Length;
        }

        var length = maxLength;
        var ray = new CollisionRay(origin, direction, (int)CollisionGroup.Opaque);
        // returnOnFirstHit: true would return whichever fixture the broadphase tree visits first, not the
        //      nearest, so the beam could run on past a closer obstacle. Take the minimum of every hit.
        foreach (var result in _physicsSystem.IntersectRay(
                     mapId,
                     ray,
                     length,
                     ignoredEnt: uid,
                     returnOnFirstHit: false))
        {
            length = MathF.Min(length, result.Distance);
        }

        stateComponent.MapId = mapId;
        stateComponent.Origin = origin;
        stateComponent.Direction = direction;
        stateComponent.MaxLength = maxLength;
        stateComponent.Length = length;
        stateComponent.ResolvedAt = curTime;
        stateComponent.Valid = true;

        return length;
    }

    /// <summary>
    ///     The beam as a quad extending along the facing direction from its origin.
    /// </summary>
    public static Box2Rotated GetBeamBox(in KsLaserSegment segment, float width)
    {
        return KsLaserSightMath.GetBeamBox(segment.Origin, segment.Rotation, segment.Length, width);
    }
}
