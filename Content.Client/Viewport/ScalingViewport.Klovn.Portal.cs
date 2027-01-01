using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Client._KS14.Planet;
using Content.Client._KS14.Portal;
using Content.Shared._KS14.Planet;
using Content.Shared._KS14.Portal;
using Content.Shared.Examine;
using Content.Shared.Teleportation.Components;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Profiling;
using Robust.Shared.Timing;

namespace Content.Client.Viewport
{
    /// <summary>
    ///     View portal rendering: before the viewer's own pass, the surroundings of each visible portal's
    ///         destination are rendered through a purpose-built eye into a viewport of the portal's own, for
    ///         <see cref="KsPortalOverlay"/> to composite into the portal's window.
    /// </summary>
    /// <remarks>
    ///     Each portal view covers the same world area as the main eye, at a fraction of its resolution
    ///         (<see cref="KsPortalRenderSystem.ResolutionScale"/>), and is placed by world coordinates, so no copy
    ///         is needed and the main viewport is never touched by the pre-pass.
    ///     Viewports are pooled and outlive the frame they were last used in by <see cref="PortalViewportLifetime"/>,
    ///         so a portal flickering in and out of view does not create and destroy full-size targets.
    ///     Walls on the far side hide what is behind them, if walls do for the viewer's own eye. Sight starts there where
    ///         <see cref="KsPortalSight"/> says, and not at the middle of the picture.
    ///     Z-levels: the pre-pass renders a single plain pass of the destination map no matter whether the
    ///         z-level loop runs. The overlay composites during the viewer's own map pass of that loop only
    ///         (it filters on the portal's map), so lower levels never show a portal's view. Mid-transit
    ///         the viewer's own pass is drawn through a scaled eye; the capture is still placed by world
    ///         coordinates, so it lines up but is sampled at the unscaled resolution.
    ///     Loop safety: <see cref="KsPortalRenderSystem.PassActive"/> is set for the whole pre-pass, which switches
    ///         off the portal overlay and every overlay that must not run in a portal view, and the captures are
    ///         only handed over after the last pre-pass render, so nothing here re-enters itself.
    /// </remarks>
    public sealed partial class ScalingViewport
    {
        /// <summary>
        ///     How long a portal viewport is kept after it was last used.
        /// </summary>
        private static readonly TimeSpan PortalViewportLifetime = TimeSpan.FromSeconds(2);

        /// <summary>
        ///     Windows taking up less of the view than this are not worth a render.
        /// </summary>
        private const float MinimumWindowFraction = 0.0005f;

        /// <summary>
        ///     Windows taking up less of the view than this count as far, for <see cref="KsPortalRenderSystem.FarUpdateInterval"/>.
        /// </summary>
        private const float FarWindowFraction = 0.08f;

        private sealed class PortalViewport
        {
            public IClydeViewport Viewport = default!;
            public Vector2i Size;
            public Vector2 RenderScale;
            public bool Filter;
            public TimeSpan IdleSince;
            public bool UsedThisFrame;

            public bool HasCapture;
            public long CaptureFrame;
            public KsPortalCaptureView CaptureView;
        }

        [Dependency] private ProfManager _portalProf = default!;
        [Dependency] private IGameTiming _portalTiming = default!;

        private readonly Dictionary<EntityUid, PortalViewport> _portalViewports = [];
        private readonly List<PortalViewport> _portalFreeViewports = [];
        private readonly List<EntityUid> _portalReleaseScratch = [];
        private readonly List<Vector2> _wrapReleaseScratch = [];
        private readonly List<PortalCandidate> _portalCandidates = [];
        private readonly List<KsPortalDraw> _portalDraws = [];
        private long _portalFrame;

        private readonly Robust.Shared.Graphics.Eye _portalEye = new Robust.Shared.Graphics.Eye();

        private KsPortalRenderSystem? _portalSystem;
        private SharedTransformSystem? _portalTransformSystem;

        private readonly record struct PortalCandidate(
            EntityUid Uid,
            EntityUid Destination,
            float DistanceSquared,
            Vector2 Position,
            Angle Rotation,
            Vector2 Viewer,
            Vector2 SegmentStart,
            Vector2 SegmentEnd,
            bool Far,
            List<Vector2> Triangles,
            DrawVertexUV2D[] Vertices);

        private readonly List<List<Vector2>> _portalTrianglePool = [];
        private readonly List<DrawVertexUV2D[]> _portalVertexPool = [];
        private ExamineSystemShared? _portalExamineSystem;

        private void DrawPortalPrePass(IRenderHandle handle)
        {
            _portalDraws.Clear();
            _portalFrame++;

            foreach (var entry in _portalViewports.Values)
                entry.UsedThisFrame = false;

            _portalSystem = _entityManager.System<KsPortalRenderSystem>(); // released again in EndPortalPass
            _wrapSystem = _entityManager.System<KsPlanetWrapRenderSystem>();
            _wrapDraws.Clear();

            foreach (var entry in _wrapViewports.Values)
                entry.UsedThisFrame = false;

            using (_portalProf.Group("KsPortal pre-pass"))
            {
                var rendered = 0;

                // A wrapping planet's edges, whatever the portal settings: they are the ground, not a gadget.
                if (_eye != null && _viewport != null)
                {
                    KsPortalRenderSystem.PassActive = true;

                    try
                    {
                        using (_portalProf.Group("KsPlanet wrap"))
                        {
                            DrawPlanetWrapPrePass(_eye);
                        }
                    }
                    finally
                    {
                        KsPortalRenderSystem.PassActive = false;
                    }
                }

                if (_portalSystem.Enabled &&
                    _portalSystem.MaxRendered > 0 &&
                    _eye != null &&
                    _eye.Position.MapId != MapId.Nullspace &&
                    _viewport != null)
                {
                    _portalTransformSystem = _entityManager.System<SharedTransformSystem>();

                    using (_portalProf.Group("KsPortal candidates"))
                    {
                        CollectPortalCandidates(_eye);
                    }

                    KsPortalRenderSystem.PassActive = true;

                    try
                    {
                        var drawn = 0;
                        foreach (var candidate in _portalCandidates)
                        {
                            if (drawn >= _portalSystem.MaxRendered)
                                break;

                            if (!PreparePortal(_eye, candidate, out var wasRendered))
                                continue;

                            drawn++;

                            if (wasRendered)
                                rendered++;
                        }
                    }
                    finally
                    {
                        KsPortalRenderSystem.PassActive = false;
                    }
                }

                _portalProf.WriteValue("KsPortal rendered", ProfData.Int32(rendered));
                _portalProf.WriteValue("KsPortal visible", ProfData.Int32(_portalDraws.Count));
            }

            ReleaseUnusedPortalViewports();

            if (_portalDraws.Count > 0)
                _portalSystem.SetActive(_viewport!, _portalDraws);

            if (_wrapDraws.Count > 0)
                _wrapSystem.SetActive(_viewport!, _wrapDraws);
        }

        private void EndPortalPass()
        {
            // A pointer left behind would let another viewport composite this one's captures.
            _portalSystem?.ClearActive();
            _wrapSystem?.ClearActive();

            // Looked up again by the next pass: this viewport outlives a connection's systems, and a copy kept between
            //      frames would keep the old connection's whole entity world alive after a disconnect.
            _portalSystem = null;
            _wrapSystem = null;
            _portalTransformSystem = null;
            _portalExamineSystem = null;
        }

        private void CollectPortalCandidates(IEye eye)
        {
            _portalCandidates.Clear();

            var eyeCentre = eye.Position.Position + eye.Offset;
            var worldSize = GetPortalWorldSize(eye);
            var eyeBounds = KsPortalTransform.GetEyeWorldBounds(eyeCentre, eye.Rotation, worldSize).CalcBoundingBox();
            var mapId = eye.Position.MapId;

            // The viewer is the player's own body when it is on this map, which is where the occluder-like
            //      shadow is cast from; a camera or a ghost orbiting elsewhere falls back to the eye.
            var viewerPosition = eyeCentre;
            if (_playerManager.LocalEntity is { } localUid &&
                _entityManager.TryGetComponent<TransformComponent>(localUid, out var localTransform) &&
                localTransform.MapID == mapId)
                viewerPosition = _portalTransformSystem!.GetWorldPosition(localTransform);

            _portalExamineSystem = _entityManager.System<ExamineSystemShared>();
            var extrusion = eyeBounds.Width + eyeBounds.Height + (viewerPosition - eyeCentre).Length() + 10f;
            var poolIndex = 0;
            var farDistanceSquared = worldSize.X * worldSize.X * 0.25f;

            var enumerator = _entityManager.EntityQueryEnumerator<KsPortalViewComponent, LinkedEntityComponent, TransformComponent>();
            while (enumerator.MoveNext(out var portalUid, out var viewComponent, out var linkedComponent, out var transformComponent))
            {
                if (!viewComponent.Enabled ||
                    !viewComponent.Rendered ||
                    transformComponent.MapID != mapId ||
                    linkedComponent.LinkedEntities.Count == 0)
                    continue;

                var destinationUid = default(EntityUid);
                foreach (var linked in linkedComponent.LinkedEntities)
                {
                    destinationUid = linked;
                    break;
                }

                if (destinationUid == portalUid || !destinationUid.IsValid())
                    continue;

                var (position, rotation) = _portalTransformSystem!.GetWorldPositionRotation(transformComponent);

                // A doorway with no direction of its own is turned square to the viewer. Only the window turns: the
                //      view through it still follows the portals' real rotations.
                var doorwayRotation = rotation;
                if (viewComponent.FacesViewer)
                {
                    var towardsPortal = position - viewerPosition;
                    if (towardsPortal.LengthSquared() < KsPortalTransform.MinimumViewerDistance * KsPortalTransform.MinimumViewerDistance)
                        continue;

                    doorwayRotation = KsPortalTransform.GetFacingRotation(towardsPortal);
                }

                KsPortalTransform.GetSegment(position, doorwayRotation, viewComponent.Width, out var segmentStart, out var segmentEnd);

                var segmentBounds = new Box2(
                    Vector2.Min(segmentStart, segmentEnd),
                    Vector2.Max(segmentStart, segmentEnd)).Enlarged(0.01f);
                if (!segmentBounds.Intersects(eyeBounds))
                    continue;

                // Windows too small to see are not worth a render, let alone a ray cast.
                var fraction = KsPortalTransform.EstimateWindowFraction(viewerPosition, segmentStart, segmentEnd, eyeCentre, worldSize);
                if (fraction < MinimumWindowFraction)
                    continue;

                // Walls in front of the portal must not reveal what is behind it. Done before the window is
                //      built, so a portal behind a wall costs nothing more.
                var portalCoordinates = new MapCoordinates(position, mapId);
                if (!_portalExamineSystem.InRangeUnOccluded(
                        new MapCoordinates(viewerPosition, mapId), portalCoordinates, range: 0f, predicate: null))
                    continue;

                if (poolIndex == _portalTrianglePool.Count)
                {
                    _portalTrianglePool.Add([]);
                    _portalVertexPool.Add(new DrawVertexUV2D[KsPortalTransform.WindowVertexCount]);
                }

                var triangles = _portalTrianglePool[poolIndex];

                // A viewer right on the line of the doorway has no shadow to speak of.
                if (!KsPortalTransform.TryGetVisibleWindow(viewerPosition, segmentStart, segmentEnd, extrusion, triangles))
                    continue;

                poolIndex++;

                var distanceSquared = (position - eyeCentre).LengthSquared();

                _portalCandidates.Add(new PortalCandidate(
                    portalUid,
                    destinationUid,
                    distanceSquared,
                    position,
                    rotation,
                    viewerPosition,
                    segmentStart,
                    segmentEnd,
                    fraction < FarWindowFraction || distanceSquared > farDistanceSquared,
                    triangles,
                    _portalVertexPool[poolIndex - 1]));
            }

            _portalCandidates.Sort(static (first, second) => first.DistanceSquared.CompareTo(second.DistanceSquared));
        }

        /// <summary>
        ///     The world area the main viewport shows through an eye.
        /// </summary>
        private Vector2 GetPortalWorldSize(IEye eye)
        {
            return (Vector2)_viewport!.Size / (EyeManager.PixelsPerMeter * _viewport.RenderScale * eye.Scale);
        }

        /// <summary>
        ///     Makes sure the portal's viewport holds a current picture, rendering it unless a recent one is still
        ///         good, and queues the window for the overlay.
        /// </summary>
        private bool PreparePortal(IEye eye, PortalCandidate candidate, out bool wasRendered)
        {
            wasRendered = false;
            var destinationUid = candidate.Destination;

            if (!_entityManager.EntityExists(destinationUid) ||
                !_entityManager.TryGetComponent<TransformComponent>(destinationUid, out var destinationTransform) ||
                destinationTransform.MapID == MapId.Nullspace ||
                (_entityManager.GetComponent<MetaDataComponent>(destinationUid).Flags & MetaDataFlags.Detached) != 0)
                return false;

            var (destinationPosition, destinationRotation) =
                _portalTransformSystem!.GetWorldPositionRotation(destinationTransform);

            var mainEyeCentre = eye.Position.Position + eye.Offset;
            KsPortalTransform.GetPortalEye(
                mainEyeCentre,
                eye.Rotation,
                candidate.Position,
                candidate.Rotation,
                destinationPosition,
                destinationRotation,
                out var eyeCentre,
                out var eyeRotation);

            var entry = AcquireViewport(_portalViewports, candidate.Uid);
            entry.UsedThisFrame = true;

            Vector2 CarryThrough(Vector2 point) => KsPortalTransform.MapPoint(
                point, candidate.Position, candidate.Rotation, destinationPosition, destinationRotation);

            var captureView = new KsPortalCaptureView(
                destinationTransform.MapID,
                eyeCentre,
                eyeRotation,
                eye.Scale,
                CarryThrough(candidate.Viewer),
                eye.DrawFov);

            if (!CanReuseCapture(entry, candidate.Far, captureView))
            {
                using (_portalProf.Group("KsPortal render"))
                {
                    Vector2? sightOrigin = captureView.DrawFov
                        ? _entityManager.System<KsPortalSightSystem>().FindOrigin(
                            captureView.MapId,
                            captureView.Viewer,
                            CarryThrough(candidate.SegmentStart),
                            CarryThrough(candidate.SegmentEnd))
                        : null;

                    // The engine draws FOV only with light, so a viewer with it sees a lit view whatever the setting,
                    //      also while sight has nowhere to start and FOV is left out.
                    captureView.Aim(_portalEye, sightOrigin, drawLight: eye.DrawLight && (captureView.DrawFov || _portalSystem!.Lighting));

                    entry.Viewport.Eye = _portalEye;
                    entry.Viewport.Render();
                    entry.Viewport.Eye = null;
                }

                entry.HasCapture = true;
                entry.CaptureFrame = _portalFrame;
                entry.CaptureView = captureView;
                wasRendered = true;
            }

            // The capture covers the main eye's world area, whatever the resolution it was rendered at.
            if (!KsPortalTransform.TryGetWindowRegion(
                    mainEyeCentre, eye.Rotation, GetPortalWorldSize(eye), candidate.Triangles, out var fullBox, out _))
                return wasRendered;

            // The window is drawn as its own triangles, each vertex taking the capture's pixel at its place, so
            //      nothing outside the window can be drawn whatever else is in the stencil buffer.
            var vertices = candidate.Vertices;
            for (var index = 0; index < vertices.Length; index++)
            {
                var vertex = candidate.Triangles[index];
                vertices[index] = new DrawVertexUV2D(
                    vertex,
                    KsPortalTransform.GetCaptureUV(vertex, mainEyeCentre, eye.Rotation, fullBox));
            }

            _portalDraws.Add(new KsPortalDraw(entry.Viewport.RenderTarget.Texture, vertices, eye.Position.MapId));

            return true;
        }

        /// <summary>
        ///     Whether a far portal's picture from a few frames ago can be shown again. It is placed by world
        ///         position, so it is only right while the eye it was rendered for has not moved.
        /// </summary>
        private bool CanReuseCapture(PortalViewport entry, bool far, KsPortalCaptureView view)
        {
            var interval = _portalSystem!.FarUpdateInterval;

            return far &&
                   interval > 1 &&
                   entry.HasCapture &&
                   _portalFrame - entry.CaptureFrame < interval &&
                   entry.CaptureView.ShowsSameAs(view);
        }

        /// <summary>
        ///     The viewport a portal, or a view across a planet's edge, renders into: its own from earlier if it still
        ///         has one, otherwise an idle one of the right size, otherwise a new one.
        /// </summary>
        /// <param name="resolutionScale">Of the main view's; the portal setting if not given.</param>
        /// <param name="filter">
        ///     Whether the picture is smoothed when drawn: right for a portal, drawn scaled and turned; wrong for a view
        ///         drawn pixel for pixel, where smoothing only blurs fine textures into stripes.
        /// </param>
        private PortalViewport AcquireViewport<TKey>(
            Dictionary<TKey, PortalViewport> owned,
            TKey portalUid,
            float? resolutionScale = null,
            bool filter = true) where TKey : notnull
        {
            KsPortalTransform.GetReducedViewport(
                _viewport!.Size,
                _viewport.RenderScale,
                resolutionScale ?? _portalSystem!.ResolutionScale,
                out var size,
                out var renderScale);

            if (owned.TryGetValue(portalUid, out var existing))
            {
                if (existing.Size == size && existing.RenderScale == renderScale && existing.Filter == filter)
                    return existing;

                // The viewport was resized, or the resolution setting changed, underneath it.
                existing.Viewport.Dispose();
                owned.Remove(portalUid);
            }

            PortalViewport? entry = null;

            for (var index = _portalFreeViewports.Count - 1; index >= 0; index--)
            {
                var free = _portalFreeViewports[index];
                if (free.Size != size || free.RenderScale != renderScale || free.Filter != filter)
                    continue;

                _portalFreeViewports.RemoveAt(index);
                entry = free;
                break;
            }

            if (entry == null)
            {
                var viewport = _clyde.CreateViewport(
                    size,
                    new TextureSampleParameters { Filter = filter },
                    name: "ks-portal-view");

                viewport.RenderScale = renderScale;
                viewport.ClearColor = Color.Black;

                entry = new PortalViewport
                {
                    Viewport = viewport,
                    Size = size,
                    RenderScale = renderScale,
                    Filter = filter,
                };
            }

            // A reused viewport still holds some other portal's picture.
            entry.HasCapture = false;
            owned[portalUid] = entry;
            return entry;
        }

        /// <summary>
        ///     Takes the viewport of every portal not used this frame off that portal and parks it for reuse, and
        ///         disposes the ones that have sat idle for too long, or beyond what the pool can ever need.
        /// </summary>
        private void ReleaseUnusedPortalViewports()
        {
            var now = _portalTiming.RealTime;

            ParkUnusedViewports(_portalViewports, _portalReleaseScratch, now);
            ParkUnusedViewports(_wrapViewports, _wrapReleaseScratch, now);

            // Up to three views across a planet's edges, besides the portals.
            var maximumIdle = Math.Max(0, (_portalSystem?.MaxRendered ?? 0) + KsPlanetWrap.MaxViewsAcross - _portalViewports.Count - _wrapViewports.Count);

            for (var index = _portalFreeViewports.Count - 1; index >= 0; index--)
            {
                var free = _portalFreeViewports[index];
                if (now - free.IdleSince < PortalViewportLifetime && _portalFreeViewports.Count <= maximumIdle)
                    continue;

                free.Viewport.Dispose();
                _portalFreeViewports.RemoveAt(index);
            }
        }

        /// <summary>
        ///     Takes the viewports not used this frame off their owners and parks them for reuse.
        /// </summary>
        private void ParkUnusedViewports<TKey>(Dictionary<TKey, PortalViewport> owned, List<TKey> scratch, TimeSpan now)
            where TKey : notnull
        {
            if (owned.Count == 0)
                return;

            scratch.Clear();

            foreach (var (key, entry) in owned)
            {
                if (!entry.UsedThisFrame)
                    scratch.Add(key);
            }

            foreach (var key in scratch)
            {
                var entry = owned[key];
                owned.Remove(key);
                entry.IdleSince = now;
                entry.HasCapture = false;
                _portalFreeViewports.Add(entry);
            }
        }

        private void ReleasePortalViewports()
        {
            foreach (var entry in _portalViewports.Values)
                entry.Viewport.Dispose();

            foreach (var entry in _wrapViewports.Values)
                entry.Viewport.Dispose();

            _wrapViewports.Clear();
            _wrapDraws.Clear();

            foreach (var entry in _portalFreeViewports)
                entry.Viewport.Dispose();

            _portalViewports.Clear();
            _portalFreeViewports.Clear();
            _portalDraws.Clear();
        }
    }
}
