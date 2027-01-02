using System.Collections.Generic;
using System.Numerics;
using Content.Shared._KS14.Portal;
using Content.Shared.Examine;
using Robust.Shared.Map;

namespace Content.Client.Viewport
{
    public sealed partial class ScalingViewport
    {
        /// <summary>
        ///     The window a viewer has through a portal's doorway, which takes only the part of the doorway that is in
        ///         their sight.
        /// </summary>
        /// <param name="extrusion">How far past the doorway the window reaches.</param>
        /// <param name="triangles">Filled with the window, if there is one.</param>
        /// <returns>False if there is nothing to see through it.</returns>
        private bool TryGetPortalWindow(
            MapCoordinates viewer,
            Vector2 segmentStart,
            Vector2 segmentEnd,
            float extrusion,
            List<Vector2> triangles)
        {
            // Walls in front of the portal must not reveal what is behind it. Done before the window is built, so a
            //      portal behind a wall costs no more than the rays that find it hidden.
            if (!KsPortalTransform.TryGetVisiblePart(
                    ref segmentStart,
                    ref segmentEnd,
                    (ExamineSystem: _portalExamineSystem!, Viewer: viewer),
                    static (point, state) => state.ExamineSystem.InRangeUnOccluded(
                        state.Viewer, new MapCoordinates(point, state.Viewer.MapId), range: 0f, predicate: null)))
                return false;

            // A viewer right on the line of the doorway has no shadow to speak of.
            return KsPortalTransform.TryGetVisibleWindow(viewer.Position, segmentStart, segmentEnd, extrusion, triangles);
        }
    }
}
