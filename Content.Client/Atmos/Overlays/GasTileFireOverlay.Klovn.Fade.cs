using Content.Client._KS14.Atmos.GasOverlayFade;
using Content.Shared.Atmos;
using Content.Shared.Atmos.EntitySystems;
using Robust.Client.Graphics;

namespace Content.Client.Atmos.Overlays;

public sealed partial class GasTileFireOverlay
{
    /// <summary>
    ///     A fire fades in or out, and a change of fire state cross-fades with one of the two always fully
    ///         opaque, so that the tile does not dim halfway.
    /// </summary>
    private static void KsDrawFadingChunk(
        DrawingHandleWorld drawHandle,
        GasOverlayChunk chunk,
        KsGasChunkFade fade,
        Box2i localBounds,
        Texture[][] frames,
        int[] frameCounter)
    {
        var progress = fade.Progress;
        for (var tile = 0; tile < KsGasChunkFade.TileCount; tile++)
        {
            var from = fade.FromFire(tile);
            var to = chunk.TileData[tile].FireState;
            if (from == 0 && to == 0)
                continue;

            var index = chunk.Origin + new Vector2i(tile % SharedGasTileOverlaySystem.ChunkSize, tile / SharedGasTileOverlaySystem.ChunkSize);
            if (!localBounds.Contains(index))
                continue;

            if (from != 0 && from != to)
            {
                var alpha = to == 0 ? 1f - progress : Math.Min(1f, 2f - 2f * progress);
                drawHandle.DrawTexture(frames[from - 1][frameCounter[from - 1]], index, Color.White.WithAlpha(alpha));
            }

            if (to != 0)
            {
                var alpha = from == to ? 1f : from == 0 ? progress : Math.Min(1f, 2f * progress);
                drawHandle.DrawTexture(frames[to - 1][frameCounter[to - 1]], index, Color.White.WithAlpha(alpha));
            }
        }
    }
}
