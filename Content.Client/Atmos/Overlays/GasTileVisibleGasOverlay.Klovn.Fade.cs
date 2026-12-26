using Content.Client._KS14.Atmos.GasOverlayFade;
using Content.Shared.Atmos;
using Content.Shared.Atmos.EntitySystems;
using Robust.Client.Graphics;

namespace Content.Client.Atmos.Overlays;

public sealed partial class GasTileVisibleGasOverlay
{
    private static void KsDrawFadingChunk(
        DrawingHandleWorld drawHandle,
        GasOverlayChunk chunk,
        KsGasChunkFade fade,
        Box2i localBounds,
        int gasCount,
        Texture[][] frames,
        int[] frameCounter)
    {
        // Every tile, unlike GasChunkEnumerator: a tile whose data was just removed still has gas to fade out.
        for (var tile = 0; tile < KsGasChunkFade.TileCount; tile++)
        {
            var index = chunk.Origin + new Vector2i(tile % SharedGasTileOverlaySystem.ChunkSize, tile / SharedGasTileOverlaySystem.ChunkSize);
            if (!localBounds.Contains(index))
                continue;

            var to = chunk.TileData[tile].Opacity;
            for (var gas = 0; gas < gasCount; gas++)
            {
                var opacity = fade.Opacity(tile, gas, to?[gas] ?? 0);
                if (opacity > 0)
                    drawHandle.DrawTexture(frames[gas][frameCounter[gas]], index, Color.White.WithAlpha(opacity));
            }
        }
    }
}
