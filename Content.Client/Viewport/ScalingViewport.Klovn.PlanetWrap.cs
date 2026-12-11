using System.Collections.Generic;
using System.Numerics;
using Content.Client._KS14.Planet;
using Content.Client._KS14.Portal;
using Content.Shared._KS14.Planet;
using Content.Shared._KS14.Portal;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Client.Viewport
{
    /// <summary>
    ///     Views across the edges of a wrapping planet: for every edge (and corner) the main view reaches past, the
    ///         same view shifted by the planet's size, rendered once and handed to <see cref="KsPlanetWrapOverlay"/> to
    ///         draw past that edge.
    /// </summary>
    /// <remarks>
    ///     Rendered alongside portal views, with their viewports, eye and loop guard, but not counted against the portal
    ///         limit: there are at most three, and none away from an edge. Each is rendered unlit and without FOV: the
    ///         main view's lighting and FOV fall on it where it is drawn, so light and shadow run on across the edge
    ///         rather than meeting a second lighting worked out from an eye across the planet.
    /// </remarks>
    public sealed partial class ScalingViewport
    {
        private readonly Dictionary<Vector2, PortalViewport> _wrapViewports = [];
        private readonly Dictionary<Vector2, DrawVertexUV2D[]> _wrapVertices = [];
        private readonly List<KsPortalDraw> _wrapDraws = [];
        private readonly List<(Vector2 Shift, Box2 Region)> _wrapViews = [];

        private KsPlanetWrapRenderSystem? _wrapSystem;

        private void DrawPlanetWrapPrePass(IEye eye)
        {
            _wrapDraws.Clear();

            if (eye.Position.MapId == MapId.Nullspace ||
                !_entityManager.TryGetComponent<KsPlanetComponent>(
                    _entityManager.System<SharedMapSystem>().GetMapOrInvalid(eye.Position.MapId),
                    out var planet) ||
                !planet.Wrap)
            {
                return;
            }

            var centre = eye.Position.Position + eye.Offset;
            var worldSize = GetPortalWorldSize(eye);
            var seen = KsPortalTransform.GetEyeWorldBounds(centre, eye.Rotation, worldSize).CalcBoundingBox();
            var fullBox = Box2.CenteredAround(centre, worldSize);

            KsPlanetWrap.ViewsAcross(planet.Size, seen, _wrapViews);

            foreach (var (shift, region) in _wrapViews)
            {
                // Full resolution and unsmoothed: it is the ground under the player's feet, drawn pixel for pixel, and a
                //      softer strip past the edge would show, or striped ice turn to moire.
                var entry = AcquireViewport(_wrapViewports, shift, resolutionScale: 1f, filter: false);
                entry.UsedThisFrame = true;

                _portalEye.Position = new MapCoordinates(centre + shift, eye.Position.MapId);
                _portalEye.Offset = Vector2.Zero;
                _portalEye.Rotation = eye.Rotation;
                _portalEye.Scale = eye.Scale;
                _portalEye.DrawFov = false;
                _portalEye.DrawLight = false;

                entry.Viewport.Eye = _portalEye;
                entry.Viewport.Render();
                entry.Viewport.Eye = null;
                entry.HasCapture = false;

                if (!_wrapVertices.TryGetValue(shift, out var vertices))
                {
                    vertices = new DrawVertexUV2D[6];
                    _wrapVertices[shift] = vertices;
                }

                SetRectangle(vertices, region, centre, eye.Rotation, fullBox);
                _wrapDraws.Add(new KsPortalDraw(entry.Viewport.RenderTarget.Texture, vertices, eye.Position.MapId));
            }
        }

        /// <summary>
        ///     Two triangles covering a world rectangle, each corner taking the view's pixel at its place.
        /// </summary>
        private static void SetRectangle(DrawVertexUV2D[] vertices, Box2 region, Vector2 centre, Angle rotation, Box2 fullBox)
        {
            DrawVertexUV2D Corner(Vector2 point) =>
                new(point, KsPortalTransform.GetCaptureUV(point, centre, rotation, fullBox));

            var bottomLeft = Corner(region.BottomLeft);
            var bottomRight = Corner(region.BottomRight);
            var topRight = Corner(region.TopRight);
            var topLeft = Corner(region.TopLeft);

            vertices[0] = bottomLeft;
            vertices[1] = bottomRight;
            vertices[2] = topRight;
            vertices[3] = bottomLeft;
            vertices[4] = topRight;
            vertices[5] = topLeft;
        }
    }
}
