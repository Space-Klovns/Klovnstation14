using System.Numerics;
using Content.Client._KS14.Atmos.GasHaze;
using Content.Client._KS14.Atmos.GasOverlayFade;
using Content.Client._KS14.Atmos.HazeSight;
using Content.Shared._KS14.Atmos.HazeEdges;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;

namespace Content.Client.Atmos.EntitySystems;

public sealed partial class GasTileOverlaySystem
{
    [Dependency] private KsHazeSightSystem _ksHazeSightSystem = default!;
    [Dependency] private EntityQuery<KsHazeEdgesComponent> _ksHazeEdgesQuery = default!;

    private readonly KsGasHaze _ksHaze = new();
    private bool _ksGasHaze;

    /// <summary>
    ///     The eye of the viewport that gas is about to be drawn in.
    /// </summary>
    public IEye? KsHazeEye;

    /// <param name="view">What is on screen, in the grid's tiles.</param>
    /// <returns>False when gas is to be drawn tile by tile instead.</returns>
    public bool KsTryDrawAsHaze(DrawingHandleWorld handle, Entity<GasTileOverlayComponent> grid, Box2 view, Texture[][] frames, int[] frameCounter)
    {
        if (!_ksGasHaze)
            return false;

        var edges = _ksHazeEdgesQuery.CompOrNull(grid.Owner)?.Chunks;
        var sight = _ksHazeSightSystem.Get(KsHazeEye, grid.Owner);
        for (var gas = 0; gas < frames.Length; gas++)
        {
            _ksHaze.Begin(view);
            foreach (var chunk in grid.Comp.Chunks.Values)
            {
                if (_ksHaze.IsVisible(chunk.Index))
                    KsAddToHaze(chunk, gas);
            }

            _ksHaze.Draw(handle, frames[gas][frameCounter[gas]], edges, sight);
        }

        return true;
    }

    private void KsAddToHaze(GasOverlayChunk chunk, int gas)
    {
        var fade = KsGetFade(chunk);
        Vector4[]? opacities = null;
        for (var tile = 0; tile < KsGasChunkFade.TileCount; tile++)
        {
            var opacity = chunk.TileData[tile].Opacity?[gas] ?? 0;
            if (fade != null)
                opacity = fade.Opacity(tile, gas, opacity);

            if (opacity == 0)
                continue;

            opacities ??= _ksHaze.AddChunk(chunk.Index);
            opacities[tile] = new Vector4(1f, 1f, 1f, opacity / 255f);
        }
    }
}
