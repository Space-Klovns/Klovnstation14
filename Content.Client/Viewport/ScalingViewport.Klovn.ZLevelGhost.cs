using System.Collections.Generic;
using System.Numerics;
using Content.Client._KS14.ZLevel;
using Content.Client._KS14.ZLevel.Mapping;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Client.Viewport
{
    /// <summary>
    ///     The mapper's ghost preview (<see cref="KsZLevelGhostPreviewSystem"/>): the levels directly below and above the
    ///         viewed one, each rendered as one more pass at the viewer's own scale and blitted translucently over the
    ///         finished picture, so their tiles line up with the level being edited.
    /// </summary>
    /// <remarks>
    ///     Drawn over the whole picture rather than slotted into the stack: the stack only ever draws downwards, scaled by
    ///         depth, and shows a level below only through holes in the floor. A preview at the viewer's scale, over the
    ///         floor as well, is what lets a mapper line up stairs, shafts and walls between levels.
    ///     The passes render into the viewport's own target, which the backdrop pass and screenshots read as the finished
    ///         picture, so that picture is kept aside first and put back afterwards.
    /// </remarks>
    public sealed partial class ScalingViewport
    {
        [Dependency] private IEyeManager _ghostEyeManager = default!;

        private readonly List<EntityUid> _ghostLevels = [];

        /// <summary>
        ///     Where the finished picture waits while the ghost passes use the viewport's target. Only held while the
        ///         preview is drawing.
        /// </summary>
        private IRenderTexture? _ghostKeptPicture;

        /// <summary>
        ///     Fills <paramref name="levels"/> with the maps the ghost preview draws for this viewport, below first.
        /// </summary>
        /// <returns>Whether there is anything to draw.</returns>
        internal bool KsCollectGhostLevels(List<EntityUid> levels)
        {
            levels.Clear();

            // Viewer-only: a camera or any other viewport with an eye of its own never previews.
            if (_eye == null ||
                _eye != _ghostEyeManager.CurrentEye ||
                !_entityManager.TrySystem<KsZLevelGhostPreviewSystem>(out var ghostPreviewSystem) ||
                !ghostPreviewSystem.Enabled)
                return false;

            ResolveZLevelSystems();
            try
            {
                if (!_mapSystem.TryGetMap(_eye.Position.MapId, out var mapUid))
                    return false;

                AddGhostLevel(mapUid.Value, rising: false, levels);
                AddGhostLevel(mapUid.Value, rising: true, levels);
                return levels.Count > 0;
            }
            finally
            {
                ReleaseZLevelSystems();
            }
        }

        private void AddGhostLevel(EntityUid mapUid, bool rising, List<EntityUid> levels)
        {
            if (_zLevelSystem.TryGetAdjacentZLevel(mapUid, rising, out var adjacentEntity) &&
                _entityManager.HasComponent<MapComponent>(adjacentEntity.Value.Owner))
                levels.Add(adjacentEntity.Value.Owner);
        }

        /// <summary>
        ///     Draws the ghost preview over what this frame already put on screen, if it is on.
        /// </summary>
        private void DrawGhostLevels(IRenderHandle handle, UIBox2i drawBox)
        {
            if (_viewport == null || !KsCollectGhostLevels(_ghostLevels))
            {
                ReleaseGhostLevelTarget();
                return;
            }

            var opacity = _entityManager.System<KsZLevelGhostPreviewSystem>().Opacity;
            var previousClearColor = _viewport.ClearColor;
            var keptPicture = EnsureGhostKeptPicture();

            // Copying into a render target sets the screen handle's transform to the target's own origin, and nothing
            //      sets it back: kept here, so each level and whatever this control draws next land on the control again.
            var screenTransform = handle.DrawingHandleScreen.GetTransform();

            CopyWholeTexture(handle, _viewport.RenderTarget.Texture, keptPicture);

            foreach (var levelUid in _ghostLevels)
                DrawGhostLevel(handle, drawBox, levelUid, opacity, screenTransform);

            CopyWholeTexture(handle, keptPicture.Texture, _viewport.RenderTarget);
            handle.DrawingHandleScreen.SetTransform(screenTransform);

            _viewport.ClearColor = previousClearColor;
            _viewport.Eye = _eye;
        }

        private void DrawGhostLevel(
            IRenderHandle handle,
            UIBox2i drawBox,
            EntityUid levelUid,
            float opacity,
            Matrix3x2 screenTransform)
        {
            if (!_entityManager.TryGetComponent<MapComponent>(levelUid, out var mapComponent))
                return;

            var standInEye = AimStandInEye(
                new MapCoordinates(_eye!.Position.Position, mapComponent.MapId),
                _eye.Offset,
                _eye.Rotation,
                _eye.Scale,
                // The viewer is not on this level, so their line of sight has nothing to say about it.
                drawFov: false,
                drawLight: _eye.DrawLight);

            // Cleared to nothing and flagged as a capture, so the image's alpha says exactly where this level has
            //      something and the blit leaves the rest of the picture alone. Not Color.Transparent, which is white.
            KsZLevelRenderPass.Capture = true;
            try
            {
                RenderPass(standInEye, new Color(0f, 0f, 0f, 0f));
            }
            finally
            {
                KsZLevelRenderPass.Capture = false;
            }

            handle.DrawingHandleScreen.SetTransform(screenTransform);
            handle.DrawingHandleScreen.DrawTextureRect(_viewport!.RenderTarget.Texture, drawBox, Color.White.WithAlpha(opacity));
        }

        /// <summary>
        ///     Copies a texture pixel for pixel over a target of the same size.
        /// </summary>
        private static void CopyWholeTexture(IRenderHandle handle, Texture source, IRenderTarget destination)
        {
            var screenHandle = handle.DrawingHandleScreen;
            screenHandle.RenderInRenderTarget(
                destination,
                () =>
                {
                    screenHandle.SetTransform(Matrix3x2.Identity);
                    screenHandle.DrawTextureRect(source, UIBox2.FromDimensions(Vector2.Zero, destination.Size));
                },
                new Color(0f, 0f, 0f, 0f));
        }

        private IRenderTexture EnsureGhostKeptPicture()
        {
            var size = _viewport!.RenderTarget.Size;
            if (_ghostKeptPicture != null && _ghostKeptPicture.Size == size)
                return _ghostKeptPicture;

            ReleaseGhostLevelTarget();

            _ghostKeptPicture = _clyde.CreateRenderTarget(
                size,
                new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb),
                name: "ks-zlevel-ghost-kept-picture");

            return _ghostKeptPicture;
        }

        /// <summary>
        ///     Releases the kept picture, when the preview stops and whenever the z-level targets are released.
        /// </summary>
        private void ReleaseGhostLevelTarget()
        {
            _ghostKeptPicture?.Dispose();
            _ghostKeptPicture = null;
        }
    }
}
