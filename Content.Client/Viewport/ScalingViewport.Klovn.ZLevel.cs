using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Client._KS14.ZLevel;
using Content.Client._KS14.ZLevel.Light;
using Content.Client._KS14.ZLevel.Transit;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Portal;
using Content.Shared._KS14.ZLevel;
using Content.Shared._KS14.ZLevel.Physics;
using Content.Shared._KS14.ZLevel.Transit;
using Robust.Shared.Configuration;
using Robust.Shared.IoC;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Client.Viewport
{
    /// <summary>
    ///     Z-level rendering: everything below the viewer is drawn as its own full pass into the same viewport,
    ///         back to front, each through a copy of the viewer's eye scaled down by how far below them it sits.
    /// </summary>
    public sealed partial class ScalingViewport
    {
        [Dependency] private IPlayerManager _playerManager = default!;

        // Every pass here is drawn through the stand-in eye in ScalingViewport.Klovn.StandInEye.cs, repositioned
        //      and rescaled once per z-level.

        private MapSystem _mapSystem = null!;
        private KsZLevelSystem _zLevelSystem = null!;
        private KsZLevelGapSystem _gapSystem = null!;
        private KsZLevelLightBufferSystem _lightBufferSystem = null!;
        private List<Entity<KsZLevelComponent>> _mapsToIterate = [];
        private List<Entity<KsZLevelGapComponent>> _gapsToIterate = [];
        private IRenderTarget? _zBlurBuffer;

        /// <summary>
        ///     Whether a grid crossing a gap is drawn for viewers on other z-levels.
        /// </summary>
        /// <remarks>
        ///     One extra full pass per grid in flight, for everyone above it, so it is worth being able to
        ///         turn off. A viewer standing on a gap map is unaffected either way - their own map is
        ///         always drawn.
        /// </remarks>
        private bool _drawGapLevels = true;

        /// <summary>
        ///     How much of a crossing is left when the grid making it starts to fade in for the z-level it
        ///         is arriving at, as a fraction of the whole gap.
        /// </summary>
        /// <remarks>
        ///     Deliberately far later than the fade on a falling entity, and not the same number. A faller
        ///         is one small sprite that wants picking out of the floor early; a gap pass is a
        ///         full-screen composite over the z-level below it, so a platform visible for the whole of
        ///         its descent means everyone under the shaft spends the ride looking at the underside of a
        ///         lift rather than at the room they are in.
        ///     Reaching exactly 1 at the end of the crossing is what makes the hand-off seamless: the
        ///         instant the grid lands it stops being drawn by this pass and starts being drawn by the
        ///         ordinary one for its new z-level, at full opacity either way.
        /// </remarks>
        private const float GapFadeInProgress = 0.3f;

        /// <summary>
        ///     Held so the subscription can be taken back off again. A cvar's subscriber list is rooted for
        ///         the life of the process, so a handler closing over a viewport keeps that viewport - and
        ///         the render targets hanging off it - alive forever once the control is thrown away.
        /// </summary>
        private Action<bool>? _gapLevelsCVarHandler;

        /// <summary>
        ///     The light map and floor of each z-level that lights another, taken before the drawing starts.
        /// </summary>
        /// <remarks>
        ///     Owned here rather than by the overlay that uses them because this is the only thing that can
        ///         drive the extra render passes, and the only thing that knows when the viewport they are
        ///         sized against has gone.
        /// </remarks>
        private readonly Dictionary<MapId, KsZLevelLightCapture> _zLightCaptures = [];
        private readonly List<MapId> _staleCaptures = [];
        private readonly HashSet<MapId> _capturesTakenThisFrame = [];

        /// <summary>
        ///     How much wider than the visible light target this viewport's captures have to be taken, as
        ///         measured by the overlay that composites them.
        /// </summary>
        /// <remarks>
        ///     Held per viewport rather than read straight off the system, because the system's copy is
        ///         whatever the last control to draw put there - and a surveillance camera's light target is
        ///         a different size to the main one, so its ratio is a different number.
        /// </remarks>
        private Vector2 _captureOversize = Vector2.One;

        /// <summary>
        ///     What a z-level stack is drawn for: where it is seen from, and how.
        /// </summary>
        /// <param name="TopMap">The map the view stands on: the viewer's, or a crew vehicle's for its backdrop.</param>
        /// <param name="Centre">The eye position, the same on every level, since levels share x and y.</param>
        /// <param name="Offset">The eye offset; zero where it is already in <paramref name="Centre"/>.</param>
        /// <param name="Scale">The viewer's zoom. Each level applies its depth scale on top.</param>
        /// <param name="DrawFov">FOV on the top level; never below it.</param>
        /// <param name="OwnEye">
        ///     The real eye, used for the top level while standing on it. Null draws every level through the stand-in.
        /// </param>
        /// <param name="TransitHeight">How far above the top level's floor the view is, 0 to 1.</param>
        /// <param name="Composite">
        ///     Whether each pass is blitted to the screen with the screen overlays around it. False leaves the stack in
        ///         the viewport's target for a pass drawn on top of it to blit, and skips the gap passes that fade in
        ///         over the top level, which only a blit can fade.
        /// </param>
        private readonly record struct ZLevelView(
            EntityUid TopMap,
            MapId TopMapId,
            Vector2 Centre,
            Vector2 Offset,
            Angle Rotation,
            Vector2 Scale,
            bool DrawFov,
            bool DrawLight,
            IEye? OwnEye,
            float TransitHeight,
            bool Composite);

        /// <summary>
        ///     Draws every z-level at or below the viewer, deepest first.
        /// </summary>
        /// <returns>
        ///     Whether the viewport was drawn. False means the viewer is not on a z-level stack with anything
        ///         below them, and <see cref="Draw"/> should fall back to its ordinary single pass.
        /// </returns>
        private bool TryDrawZLevels(IRenderHandle handle, UIBox2i drawBox, UIBox2i drawBoxGlobal)
        {
            ResolveZLevelSystems();
            try
            {
                return TryDrawZLevelsResolved(handle, drawBox, drawBoxGlobal);
            }
            finally
            {
                ReleaseZLevelSystems();
            }
        }

        /// <summary>
        ///     <see cref="TryDrawZLevels"/>, with the z-level systems resolved for the length of the call.
        /// </summary>
        private bool TryDrawZLevelsResolved(IRenderHandle handle, UIBox2i drawBox, UIBox2i drawBoxGlobal)
        {
            // Drawn from here rather than from DrawCrewVehicleBackdropPass, which Draw calls just before this, because
            //      this is the first call in Draw that has the handle the backdrop's light copies need.
            TryDrawCrewVehicleBackdrop(handle, drawBox, drawBoxGlobal);

            if (_eye is not { } eye ||
                !_mapSystem.TryGetMap(eye.Position.MapId, out var topMapUid))
                return false;

            var view = new ZLevelView(
                topMapUid.Value,
                eye.Position.MapId,
                eye.Position.Position,
                eye.Offset,
                eye.Rotation,
                eye.Scale,
                eye.DrawFov,
                eye.DrawLight,
                OwnEye: eye,
                GetViewerTransitHeight(),
                Composite: true);

            return TryDrawZLevelStack(handle, drawBox, drawBoxGlobal, in view, firstPassClear: null);
        }

        /// <summary>
        ///     Draws every z-level at or below a view, deepest first.
        /// </summary>
        /// <param name="firstPassClear">
        ///     What the deepest pass clears to. Black is used anyway on a frame that captured, since the capture passes
        ///         left their own output in the target.
        /// </param>
        /// <returns>
        ///     Whether the stack was drawn. False means the view's map is not on a z-level stack with anything to
        ///         layer, and the caller draws its own single pass.
        /// </returns>
        private bool TryDrawZLevelStack(
            IRenderHandle handle,
            UIBox2i drawBox,
            UIBox2i drawBoxGlobal,
            in ZLevelView view,
            Color? firstPassClear)
        {
            _mapsToIterate.Clear();

            var topMapUid = view.TopMap;
            if (!_zLevelSystem.TryGetZLevelsBelow(topMapUid, _mapsToIterate))
                return false;

            var viewerTransitHeight = view.TransitHeight;

            // Nothing below to draw, and a viewer standing on their own floor, is exactly what the ordinary
            //      single pass already does - and cheaper. Mid-transit there is still their own z-level to
            //      scale down, and KsZLevelTransitSpriteSystem compensates sprites against that scale whether
            //      this ran or not, so bailing while they are off the ground leaves the two disagreeing.
            // The third case is standing on the bottom of a stack with a lit z-level overhead: nothing below,
            //      feet on the floor, and the single pass would do. Except that this loop is the only thing
            //      that ever renders the z-level above, so bailing here is what made light from above arrive
            //      during a fall and then stop the moment it ended.
            // The fourth is the same shape: a grid arriving through the gap overhead is drawn by this loop
            //      and by nothing else, so bailing leaves an elevator - and anything riding it - popping
            //      into existence at the moment it lands instead of easing in over the end of its descent.
            if (_mapsToIterate.Count == 0 &&
                viewerTransitHeight <= 0f &&
                !WantsLightFromAbove(topMapUid) &&
                !WantsGapPass(topMapUid, anchorDepth: 0f, in view))
                return false;

            // TryGetZLevelsBelow doesn't include the map we're on
            if (!_entityManager.TryGetComponent<KsZLevelComponent>(topMapUid, out var topZLevelComponent))
                return false;

            _mapsToIterate.Add((topMapUid, topZLevelComponent));

            // Depth is fractional and measured downwards from the viewer, not from their z-level: their own
            //      floor plane sits transitHeight of their z-level's Depth below them, and the deepest map
            //      in the list is however far under that. As this list is ascending, the first (bottom-most)
            //      map is the deepest, and each pass subtracts the Depth it just drew at.
            // That fractional part is what makes the world below grow continuously as you fall instead of
            //      popping one whole z-level at a time: when the viewer crosses over, their height resets to
            //      ~1 and the list loses an entry, so every remaining map keeps the depth it already had.
            // Summed through TryGetDepthBelow rather than by adding up the list, because that is the one
            //      definition of the distance between two z-levels - and it is what resolves a viewer who is
            //      standing on a gap map to however far up that gap they have got.
            var depth = viewerTransitHeight * topZLevelComponent.Depth;
            if (_mapsToIterate.Count > 1 &&
                _zLevelSystem.TryGetDepthBelow(topMapUid, _mapsToIterate[0].Owner, out var stackDepth))
                depth += stackDepth;

            // Everything from here to the finally is drawn with the captures in scope: the capture passes
            //      themselves want them, so that a z-level is already lit from above before it lights the one
            //      below it, and the drawing passes want them for the same reason.
            _lightBufferSystem.SetActiveCaptures(_zLightCaptures);

            var captured = _lightBufferSystem.WantsCaptures;

            try
            {
                if (captured)
                    CaptureZLevelLight(handle, (topMapUid, topZLevelComponent), in view);

                // A frame that captured left those passes' output sitting in the target, and the deepest pass here
                //      would otherwise be composited over a picture of some other z-level.
                DrawZLevelPasses(handle, drawBox, drawBoxGlobal, in view, depth, captured ? Color.Black : firstPassClear);

                // Taken back off the system while this viewport is still the one that drew, so that the next
                //      frame's captures are sized against this viewport's light target and not some other
                //      control's.
                _captureOversize = _lightBufferSystem.CaptureOversize;
            }
            finally
            {
                // A pointer left behind here would have the next viewport lighting itself from this one's
                //      z-levels, at this one's scale.
                _lightBufferSystem.SetActiveCaptures(null);
            }

            // default clearcolor is black
            // yes if the very first frame ever is on a zlevel that isnt the deepest one, then yes one frame will unintentionally not clear
            _viewport!.ClearColor = Color.Black;
            return true;
        }

        /// <summary>
        ///     Draws the stack back to front, deepest first, accumulating into the one viewport target.
        /// </summary>
        private void DrawZLevelPasses(
            IRenderHandle handle,
            UIBox2i drawBox,
            UIBox2i drawBoxGlobal,
            in ZLevelView view,
            float depth,
            Color? firstPassClear)
        {
            var topMapUid = view.TopMap;

            foreach (var (mapUid, mapZLevelComponent) in _mapsToIterate)
            {
                // A stack is rebuilt wholesale from network state, so a member can briefly be an entity that is
                //      not a map, or one that has since been deleted. Skipping the pass costs a frame of that
                //      z-level; throwing out of here takes the entire UI down with it, every frame.
                if (!_entityManager.TryGetComponent<MapComponent>(mapUid, out var mapComponent))
                {
                    depth -= mapZLevelComponent.Depth;
                    continue;
                }

                var isViewerMap = mapUid == topMapUid;

                // clearcolor for all maps other than first is none
                var clearColor = firstPassClear;
                firstPassClear = null;

                var standInEye = AimStandInEye(
                    new MapCoordinates(view.Centre, mapComponent.MapId),
                    view.Offset,
                    view.Rotation,
                    _zLevelSystem.GetDepthScale(view.Scale, depth),
                    // for maps below the highest, never draw FOV. on the highest map, only draw fov if we would for a non-zlevel
                    drawFov: isViewerMap && view.DrawFov,
                    drawLight: view.DrawLight);

                // The viewer's own map is drawn through their real eye while they're standing on it, and
                //      through the scaled copy while they're above it mid-transit.
                KsZLevelRenderPass.LowerLevel = !isViewerMap;
                RenderPass(isViewerMap && depth <= 0f && view.OwnEye is { } ownEye ? ownEye : standInEye, clearColor);
                KsZLevelRenderPass.LowerLevel = false;

                if (view.Composite)
                    _viewport!.RenderScreenOverlaysBelow(handle, this, drawBoxGlobal);

                // Never blur the map the viewer is actually on
                if (!isViewerMap && _zBlurBuffer != null)
                    _clyde.BlurRenderTarget(_viewport!, _viewport!.RenderTarget, _zBlurBuffer, standInEye, 2.5f * mapZLevelComponent.Depth);

                // Each blit is covered by the next pass's opaque one, so only the last pass's screen overlays survive;
                //      a stack drawn under another pass leaves that pass to blit and run them.
                if (view.Composite)
                {
                    handle.DrawingHandleScreen.DrawTextureRect(_viewport!.RenderTarget.Texture, drawBox);
                    _viewport.RenderScreenOverlaysAbove(handle, this, drawBoxGlobal);
                }

                // Anything crossing the gap above this z-level is drawn after it and before the next one up,
                //      so an elevator between two floors is seen where it actually is rather than vanishing
                //      for the length of its ride.
                // Run for the viewer's own map too, where it is the gap directly overhead: a lift coming
                //      down to the floor you are standing on lives there for the whole of its descent, and
                //      skipping it is what made one appear out of nothing the instant it arrived.
                DrawGapPasses(handle, drawBox, drawBoxGlobal, mapUid, depth, in view);

                depth -= mapZLevelComponent.Depth;
            }
        }

        /// <summary>
        ///     Draws whatever is partway up the gap above a z-level, nearest the floor first.
        /// </summary>
        /// <remarks>
        ///     A gap map is on no stack, so nothing else in this file would ever reach one. This draws it for
        ///         viewers looking at it from elsewhere; a viewer standing on one is drawn by the ordinary
        ///         pass for their own map, which is the whole point of putting them on a map.
        ///     The depth here can be negative, which no ordinary pass ever is. A gap above the viewer really
        ///         is nearer the camera than their own floor, and drawing it scaled up accordingly is what
        ///         makes a lift descending towards you grow smoothly until it lands at exactly the scale
        ///         everything else on your floor is drawn at. Only a gap is drawn this way - a whole z-level
        ///         overhead would be a ceiling, and would hide everything.
        /// </remarks>
        private void DrawGapPasses(
            IRenderHandle handle,
            UIBox2i drawBox,
            UIBox2i drawBoxGlobal,
            EntityUid anchorUid,
            float anchorDepth,
            in ZLevelView view)
        {
            if (!_drawGapLevels)
                return;

            _gapSystem.GetGapsAnchoredTo(anchorUid, _gapsToIterate);

            foreach (var (gapUid, gapComponent) in _gapsToIterate)
            {
                // The viewer's own gap is drawn by the ordinary pass, through their real eye. Drawing it
                //      again here would put a second copy of the lift over the one they are standing on.
                if (!_entityManager.TryGetComponent<MapComponent>(gapUid, out var mapComponent) ||
                    mapComponent.MapId == view.TopMapId)
                    continue;

                // The fade below is a blit's alpha, and a stack drawn under another pass has no blit of its own: drawn
                //      into the target, the platform would be opaque from the start of its fade.
                if (anchorDepth <= 0f && !view.Composite)
                    continue;

                // A gap sits above the z-level it is anchored to, so it is that much nearer the viewer.
                var gapDepth = anchorDepth - gapComponent.Progress * gapComponent.TotalDepth;

                // Coming down onto the viewer's own floor, a platform descends through a ceiling that is
                //      never rendered, so it fades in over the last stretch rather than appearing out of
                //      nothing. Seen from a z-level above, it is descending into a shaft already in view,
                //      so it stays opaque.
                // Measured on how near the platform is to this floor plane rather than on which way it is
                //      travelling, so the two directions are the same rule: one arriving fades in over the
                //      end of its descent, and one setting off upwards fades out over the start of its
                //      climb.
                var modulate = Color.White;
                if (anchorDepth <= 0f)
                {
                    var nearness = (GapFadeInProgress - gapComponent.Progress) / GapFadeInProgress;
                    var alpha = Math.Clamp(nearness, 0f, 1f);

                    // Nothing to composite, and a full pass is the most expensive thing in this loop - so
                    //      for the nine tenths of every crossing that are invisible, skip it outright.
                    if (alpha <= 0f)
                        continue;

                    modulate = Color.White.WithAlpha(alpha);
                }

                var standInEye = AimStandInEye(
                    new MapCoordinates(view.Centre, mapComponent.MapId),
                    view.Offset,
                    view.Rotation,
                    _zLevelSystem.GetDepthScale(view.Scale, gapDepth),
                    // A crossing at or above the viewer is on their eye level, so it is sight-blocked like
                    //      anything else at their eye level - otherwise a lift arriving overhead hands everyone
                    //      underneath it a free look at whoever is riding it, through walls they could not see
                    //      through a moment earlier or a moment later.
                    // One below them is not: they are looking down an open shaft at it, and the walls carving
                    //      up their own floor are no business of a pass two floors down. That matches the rule
                    //      the ordinary stack passes already use, where only the viewer's own z-level draws it.
                    drawFov: view.DrawFov && gapDepth <= 0f,
                    drawLight: view.DrawLight);

                KsZLevelRenderPass.OverheadGap = anchorDepth <= 0f;
                try
                {
                    RenderPass(standInEye, clearColor: null);
                }
                finally
                {
                    KsZLevelRenderPass.OverheadGap = false;
                }

                if (view.Composite)
                    _viewport!.RenderScreenOverlaysBelow(handle, this, drawBoxGlobal);

                // Distance blur only, and only for a gap below. One overhead is nearer than the viewer's own
                //      floor, so there is nothing to blur it by - and a negative radius is not a thing.
                if (_zBlurBuffer != null && gapDepth > 0f)
                    _clyde.BlurRenderTarget(_viewport!, _viewport!.RenderTarget, _zBlurBuffer, standInEye, 2.5f * gapDepth);

                if (view.Composite)
                {
                    handle.DrawingHandleScreen.DrawTextureRect(_viewport!.RenderTarget.Texture, drawBox, modulate);
                    _viewport.RenderScreenOverlaysAbove(handle, this, drawBoxGlobal);
                }
            }
        }

        /// <summary>
        ///     Releases the render targets the z-level passes blur through and capture into.
        /// </summary>
        /// <remarks>
        ///     A control is not only regenerated, it is also thrown away - closing a surveillance camera window
        ///         is the ordinary way - and nothing upstream releases anything when that happens. Regeneration
        ///         alone would leave every closed viewport holding a full-size blur buffer plus two capture
        ///         targets per z-level it had drawn, for the rest of the session.
        /// </remarks>
        protected override void Dispose(bool disposing)
        {
            InvalidateZLevelState();
            ReleasePortalViewports();

            if (_gapLevelsCVarHandler != null)
            {
                IoCManager.Resolve<IConfigurationManager>()
                    .UnsubValueChanged(KsCCVars.ZLevelDrawGapLevels, _gapLevelsCVarHandler);

                _gapLevelsCVarHandler = null;
            }

            base.Dispose(disposing);
        }

        /// <summary>
        ///     Releases the render target the z-level passes blur through.
        /// </summary>
        /// <remarks>
        ///     Tied to the viewport's lifetime because the buffer is sized to match it. Without this, every
        ///         viewport regeneration - a resize, a stretch mode or render scale change - stranded a
        ///         full-size GPU render target for the rest of the session.
        /// </remarks>
        private void InvalidateZLevelState()
        {
            _zBlurBuffer?.Dispose();
            _zBlurBuffer = null;

            foreach (var capture in _zLightCaptures.Values)
                capture.Dispose();

            _zLightCaptures.Clear();

            // Sized against the same light target, and released on the same occasions.
            ReleaseCrewVehicleOutsideLight();

            // Sized against the viewport's own target.
            ReleaseGhostLevelTarget();
        }

        /// <summary>
        ///     Whether this draw has to run the pass loop purely to capture the z-level above the viewer.
        /// </summary>
        /// <remarks>
        ///     The MapComponent check catches a stack member that has since been deleted outright - a full
        ///         state reset on reconnect, most likely - because the stack is replicated as net entities and
        ///         rebuilt wholesale, and a node left pointing at a dead uid still answers yes.
        ///     It does not catch the z-level above merely having left PVS, and cannot: leaving PVS detaches
        ///         rather than deletes, and a map entity has no parent to be detached from, so its
        ///         MapComponent outlives its contents. That case is what
        ///         <see cref="KsZLevelLightBufferSystem.WantsLightFromAbove"/> is for.
        /// </remarks>
        private bool WantsLightFromAbove(EntityUid topMapUid)
        {
            return _lightBufferSystem.WantsLightFromAbove &&
                   _zLevelSystem.TryGetZLevelAbove(topMapUid, out var aboveEntity) &&
                   _entityManager.HasComponent<MapComponent>(aboveEntity.Value.Owner);
        }

        /// <summary>
        ///     Whether <see cref="DrawGapPasses"/> is going to draw anything over this z-level.
        /// </summary>
        /// <remarks>
        ///     Asked twice, for two different reasons, and it has to give the same answer to both: once to
        ///         decide whether the layered draw has to run at all when nothing else needs it - somebody on
        ///         the bottom floor of a stack with an unlit ceiling has nothing else to layer - and once to
        ///         decide whether this z-level's light map is worth capturing for the gap above it.
        ///     Since a crossing over the viewer's own floor is invisible for all but the last
        ///         <see cref="GapFadeInProgress"/> of itself, asking merely whether one exists would put that
        ///         viewer on the expensive path for the whole of every ride - two extra full passes, the gap
        ///         and the capture that lights it - and draw nothing extra for most of it.
        ///     So the tests below are <see cref="DrawGapPasses"/>'s own, in its own order. A yes here that
        ///         it then skips is a wasted capture every frame; a no is a platform lit by nothing.
        /// </remarks>
        /// <param name="anchorDepth">
        ///     How far below the viewer this z-level's floor plane sits, which is what decides whether a gap
        ///         over it is overhead - and so subject to the fade - or down a shaft in front of them.
        /// </param>
        private bool WantsGapPass(EntityUid anchorUid, float anchorDepth, in ZLevelView view)
        {
            if (!_drawGapLevels)
                return false;

            _gapSystem.GetGapsAnchoredTo(anchorUid, _gapsToIterate);

            foreach (var (gapUid, gapComponent) in _gapsToIterate)
            {
                if (!_entityManager.TryGetComponent<MapComponent>(gapUid, out var mapComponent) ||
                    mapComponent.MapId == view.TopMapId)
                    continue;

                if (anchorDepth > 0f || view.Composite && gapComponent.Progress < GapFadeInProgress)
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     Renders every z-level that lights another, purely to take its light map and its floor away
        ///         before the drawing starts.
        /// </summary>
        /// <remarks>
        ///     The engine clears the light target at the top of every pass, before any overlay gets to look at
        ///         it, so a pass can never see the one before it. Copying it out in between is the only way a
        ///         z-level can be lit by the one above it.
        ///     Walked top-down so that each capture is itself already lit from above, which is what lets the
        ///         light carry further than one z-level.
        /// </remarks>
        private void CaptureZLevelLight(IRenderHandle handle, Entity<KsZLevelComponent> topZLevel, in ZLevelView view)
        {
            _capturesTakenThisFrame.Clear();

            // The viewer's own z-level sits this far below where they are looking from, and every capture is
            //      measured from there.
            var viewerDepth = view.TransitHeight * topZLevel.Comp.Depth;

            // Nothing renders the z-level above the viewer - the stack is only ever drawn downwards - so if
            //      light is to fall onto them from it, this is the only pass that will ever exist for it.
            //      The z-level it lights is the viewer's own, hence their own depth rather than its.
            if (WantsLightFromAbove(topZLevel.Owner) &&
                _zLevelSystem.TryGetZLevelAbove(topZLevel.Owner, out var aboveEntity))
                CaptureZLevel(handle, aboveEntity.Value, viewerDepth, in view);

            // Top-down. Every z-level but the deepest lights the one under it; nothing lights from below.
            var depth = viewerDepth;
            for (var index = _mapsToIterate.Count - 1; index >= 0; index--)
            {
                // This z-level's own depth, which is also as wide as a capture for the gap above it ever
                //      needs to be: a gap sits nearer the viewer than the z-level it is anchored to, so the
                //      pass reading it sees less of the world than this one does, not more.
                var consumerDepth = depth;

                if (index >= 1)
                {
                    // Stepping down into a z-level crosses that z-level's own Depth, matching the draw loop
                    //      - and taking the step before the capture rather than after is what hands it the
                    //      depth of the z-level it is about to light rather than its own.
                    consumerDepth += _mapsToIterate[index - 1].Comp.Depth;
                }
                else
                {
                    break;
                }

                CaptureZLevel(handle, _mapsToIterate[index], consumerDepth, in view);

                depth = consumerDepth;
            }

            ReleaseUnusedCaptures();
        }

        /// <param name="consumerDepth">
        ///     How far below the viewer the z-level this capture is going to light sits - not how far down
        ///         this one is.
        /// </param>
        private void CaptureZLevel(IRenderHandle handle, Entity<KsZLevelComponent> zLevel, float consumerDepth, in ZLevelView view)
        {
            if (!_entityManager.TryGetComponent<MapComponent>(zLevel.Owner, out var mapComponent))
                return;

            _capturesTakenThisFrame.Add(mapComponent.MapId);

            var standInEye = AimStandInEye(
                new MapCoordinates(view.Centre, mapComponent.MapId),
                view.Offset,
                view.Rotation,
                // Rendered through the eye of the z-level it is about to light rather than its own, widened by
                //      the light target's skirt on top.
                // Its own scale would buy nothing: light falls straight down, so a capture is projected onto the
                //      z-level below at the same world coordinates whatever scale it was drawn at, and all its
                //      own scale decides is how much of the world it covers. Drawn at its own scale it covers
                //      less than the pass reading it can see, because that pass is further away and sees wider -
                //      and the strip of screen past the edge of the capture is then lit by nothing at all.
                _zLevelSystem.GetDepthScale(view.Scale, consumerDepth) / _captureOversize,
                // Never the viewer's FOV: this z-level is not the one they are standing on, and carving their
                //      line of sight out of it would cut shadows into light that was never theirs to block.
                drawFov: false,
                drawLight: view.DrawLight);

            // Cleared, unlike the drawing passes: the colour image is about to be used as a mask, and it can
            //      only say where this z-level is solid if nothing else is left in it.
            KsZLevelRenderPass.Capture = true;
            RenderPass(standInEye, Color.Transparent);
            KsZLevelRenderPass.Capture = false;

            var capture = EnsureCapture(mapComponent.MapId);
            capture.WorldBounds = GetEyeWorldBounds(standInEye);

            CopyIntoCapture(handle, _viewport!.LightRenderTarget.Texture, capture.Light, capture.WorldBounds);
            CopyIntoCapture(handle, _viewport.RenderTarget.Texture, capture.Colour, capture.WorldBounds);
        }

        /// <summary>
        ///     Copies a pass's output into a capture of the same size, over the world area it covers.
        /// </summary>
        /// <remarks>
        ///     Done in world space rather than as a flat pixel blit so that it is the exact inverse of how the
        ///         overlay reads it back out, and so neither has to reason about which way up a render target
        ///         is.
        /// </remarks>
        private void CopyIntoCapture(IRenderHandle handle, Texture source, IRenderTexture destination, Box2Rotated bounds)
        {
            var worldHandle = handle.DrawingHandleWorld;

            // A capture is at the light target's resolution, not the viewport's, so the eye scale it is drawn
            //      through has to be corrected by the difference. The same correction every light overlay makes.
            var captureScale = destination.Size / (Vector2)_viewport!.Size;
            var scale = _viewport.RenderScale / (Vector2.One / captureScale);
            var matrix = destination.GetWorldToLocalMatrix(_standInEye, scale);

            worldHandle.RenderInRenderTarget(
                destination,
                () =>
                {
                    worldHandle.SetTransform(matrix);
                    worldHandle.DrawTextureRect(source, bounds);
                },
                Color.Transparent
            );
        }

        /// <summary>
        ///     The world area an eye covers in this viewport, which is what places a capture correctly in a
        ///         pass drawn at a different depth scale.
        /// </summary>
        private Box2Rotated GetEyeWorldBounds(IEye eye)
        {
            var worldSize = (Vector2)_viewport!.Size
                / (EyeManager.PixelsPerMeter * _viewport.RenderScale * eye.Scale);

            // Turned by minus the eye's rotation, as the engine's own bounds are. Plus here was wrong for
            //      any rotated eye, which includes every portal pass whose portals are turned relative to
            //      each other.
            return KsPortalTransform.GetEyeWorldBounds(eye.Position.Position + eye.Offset, eye.Rotation, worldSize);
        }

        private KsZLevelLightCapture EnsureCapture(MapId mapId)
        {
            var size = _viewport!.LightRenderTarget.Size;

            if (_zLightCaptures.TryGetValue(mapId, out var capture) && capture.Light.Size == size)
                return capture;

            // Either new, or the light resolution changed underneath it.
            capture?.Dispose();

            capture = new KsZLevelLightCapture
            {
                // Matches the engine's own light target format, so the high dynamic range a bright light
                //      lands in the buffer with survives being copied out of it.
                Light = _clyde.CreateLightRenderTarget(size, $"ks-zlevel-light-{mapId}"),

                // Needs a real alpha channel, which the light format has none of - the alpha is the whole
                //      point of keeping the colour image at all.
                Colour = _clyde.CreateRenderTarget(
                    size,
                    new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb),
                    name: $"ks-zlevel-floor-{mapId}"),
            };

            _zLightCaptures[mapId] = capture;
            return capture;
        }

        /// <summary>
        ///     Drops every capture this draw did not take, which is the only thing that keeps the set down to
        ///         the z-levels actually lighting something right now.
        /// </summary>
        /// <remarks>
        ///     Keyed on what was taken rather than on the stack, because a z-level can stop being captured
        ///         while remaining perfectly valid: the deepest one is captured only while something is
        ///         crossing the gap above it, so a stack test would hold two full-size render targets for the
        ///         rest of the round after a single lift ride. A deleted map falls out of this for free,
        ///         since nothing can capture one.
        ///     Run after the captures rather than before them so that "this frame" means this frame.
        /// </remarks>
        private void ReleaseUnusedCaptures()
        {
            if (_zLightCaptures.Count == 0)
                return;

            _staleCaptures.Clear();

            foreach (var (mapId, _) in _zLightCaptures)
            {
                if (!_capturesTakenThisFrame.Contains(mapId))
                    _staleCaptures.Add(mapId);
            }

            foreach (var mapId in _staleCaptures)
            {
                _zLightCaptures[mapId].Dispose();
                _zLightCaptures.Remove(mapId);
            }
        }

        /// <summary>
        ///     Points the viewport back at the viewer's own eye if a z-level pass currently has it aimed at a
        ///         different map, and hands back whatever it displaced so it can be put straight back.
        /// </summary>
        /// <remarks>
        ///     Every pass aims the viewport's eye at its own z-level for the length of its render, and world
        ///         overlays are drawn inside that render. Anything converting screen coordinates through this
        ///         control mid-pass therefore gets an answer on the wrong map: the placement preview asks for
        ///         the mouse position and compares it against the grid its drag started on, which is on the
        ///         player's map, and the mismatch is an error log per overlay per pass per frame.
        ///     Only a differing map is corrected. A pass on the viewer's own z-level may legitimately carry a
        ///         different scale while they are mid-transit, and screen conversions should use that scale
        ///         because it is what was actually drawn.
        ///     Only the screen-to-map direction is corrected, too. A screen position is the player's, so it has
        ///         to resolve on the player's map - but a world-to-screen conversion is placing something whose
        ///         map is already known, and overlays that do it inside a pass (PopupOverlay, MapTextOverlay)
        ///         filter on that pass's MapId first and want the scale that pass was drawn at.
        /// </remarks>
        private IEye? SwapToViewerEyeIfOffMap()
        {
            if (_eye == null ||
                _viewport?.Eye is not { } passEye ||
                passEye.Position.MapId == _eye.Position.MapId)
                return null;

            _viewport.Eye = _eye;
            return passEye;
        }

        private void RestorePassEye(IEye? passEye)
        {
            if (passEye != null && _viewport != null)
                _viewport.Eye = passEye;
        }

        /// <summary>
        ///     How far above their own z-level's floor plane the viewer currently is, 0 to 1.
        /// </summary>
        private float GetViewerTransitHeight()
        {
            // The MapID check stops a viewport that isn't the player's own - a surveillance camera, say - from
            //      inheriting the player's transit height.
            if (_eye == null ||
                _playerManager.LocalEntity is not { } localUid ||
                !_entityManager.TryGetComponent<TransformComponent>(localUid, out var transformComponent) ||
                transformComponent.MapID != _eye.Position.MapId)
                return 0f;

            // Only a fall. Someone riding a grid across a gap is standing on a gap map, which is a place in
            //      its own right rather than a height above one, so their altitude comes out of the depth to
            //      the z-levels below them like everybody else's.
            if (_entityManager.TryGetComponent<KsZLevelTransitComponent>(localUid, out var transitComponent))
                return Math.Clamp(transitComponent.Height, 0f, 1f);

            return 0f;
        }

        /// <summary>
        ///     Looks the z-level systems up again for one draw. Every connection makes new systems while this viewport
        ///         lives on, so a copy kept from the first would draw with shut-down systems and keep that connection's
        ///         whole entity world alive. Each lookup is one dictionary read.
        /// </summary>
        private void ResolveZLevelSystems()
        {
            _mapSystem = _entityManager.System<MapSystem>();
            _zLevelSystem = _entityManager.System<KsZLevelSystem>();
            _gapSystem = _entityManager.System<KsZLevelGapSystem>();
            _lightBufferSystem = _entityManager.System<KsZLevelLightBufferSystem>();
        }

        /// <summary>
        ///     Drops the systems <see cref="ResolveZLevelSystems"/> looked up, so that between draws, and after a
        ///         disconnect, this viewport holds nothing of the old entity world.
        /// </summary>
        private void ReleaseZLevelSystems()
        {
            _mapSystem = null!;
            _zLevelSystem = null!;
            _gapSystem = null!;
            _lightBufferSystem = null!;
        }

        /// <summary>
        ///     Rebuilds the state the z-level passes need, alongside the viewport itself.
        /// </summary>
        private void RegenerateZLevelState(Vector2i size, TextureSampleParameters sampleParameters)
        {
            // Subscribed here rather than read per frame, and only once however often this is regenerated.
            if (_gapLevelsCVarHandler == null)
            {
                _gapLevelsCVarHandler = value => _drawGapLevels = value;
                IoCManager.Resolve<IConfigurationManager>()
                    .OnValueChanged(KsCCVars.ZLevelDrawGapLevels, _gapLevelsCVarHandler, invokeImmediately: true);
            }

            // Never leave an old one behind, in case this is reached without an InvalidateZLevelState first.
            InvalidateZLevelState();

            _zBlurBuffer = _clyde.CreateRenderTarget(
                size,
                new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb),
                sampleParameters: sampleParameters);
        }
    }
}
