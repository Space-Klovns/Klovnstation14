using System.Numerics;
using Content.Client._KS14.Sensors;
using Content.Shared._KS14.Sensors;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Shuttles.UI;

/// <summary>The radar's drawing of its own grid's sensor coverage fans, each sensor type shown the way the operator set.</summary>
public sealed class KsCoverageFans
{
    /// <summary>Per-sensor-type display mode (off / outline / filled), cycled from the toggle buttons.</summary>
    public Dictionary<KsSensorType, KsCoverageDisplayMode> Modes { get; } = new()
    {
        [KsSensorType.VisualSearch] = KsCoverageDisplayMode.Outline,
        [KsSensorType.IRST] = KsCoverageDisplayMode.Outline,
        [KsSensorType.Radar] = KsCoverageDisplayMode.Outline,
        [KsSensorType.Elint] = KsCoverageDisplayMode.Outline,
        [KsSensorType.Rwr] = KsCoverageDisplayMode.Outline,
        [KsSensorType.Jammer] = KsCoverageDisplayMode.Outline,
    };

    /// <summary>Per-frame scratch for a fan's vertices.</summary>
    private Vector2[] _verts = Array.Empty<Vector2>();

    /// <summary>
    ///     Outlines the console grid's own sensor coverage fans, each cut short wherever
    ///         the hull or another grid blocks the line of sight. The apex arrives
    ///         grid-local so the fan follows the ship every frame; a fan's boundary
    ///         arrives as world-oriented offsets (see
    ///         <see cref="KsSensorRegionState.WorldOffsets"/>) so its occlusion notches
    ///         hold their world bearing while the ship spins, and a jammer wedge stays
    ///         fully grid-local because it follows its mount.
    /// </summary>
    public void Draw(DrawingHandleScreen handle, in KsScopeFrame frame, List<KsSensorRegionState>? regions, Matrix3x2 gridToView, NetEntity ownGrid)
    {
        if (regions == null)
            return;

        foreach (var region in regions)
        {
            // Own-grid sensors only: relayed ally cones belong to the sector map's
            // network picture, not the close-range scope. A wedge needs the apex plus
            // at least two boundary points.
            if (region.Grid != ownGrid || region.Relayed || region.Points.Count < 3)
                continue;

            var mode = Modes.GetValueOrDefault(region.Type, KsCoverageDisplayMode.Outline);
            if (mode == KsCoverageDisplayMode.Off)
                continue;

            KsRegionDraw.Draw(handle, frame, region, gridToView, filled: mode == KsCoverageDisplayMode.Filled, ref _verts);
        }
    }
}
