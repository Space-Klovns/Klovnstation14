using System.Numerics;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Systems;
using Robust.Client.Graphics;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;

namespace Content.Client._KS14.Shuttles.UI;

/// <summary>
///     Upstream's IFF labels, for a radar with an open picture: each grid's name and distance, and its coordinates when
///         it's on the scope. A sensor console has <see cref="KsContactLabels"/> for this.
/// </summary>
public sealed class KsIffLabels(Font font, SharedShuttleSystem shuttleSystem, SharedTransformSystem transformSystem)
{
    /// <summary>Draws one grid's label below it, kept to the edge of the scope for a grid off it.</summary>
    public void Draw(
        DrawingHandleScreen handle,
        in KsScopeFrame frame,
        Entity<MapGridComponent, PhysicsComponent, IFFComponent?> grid,
        Matrix3x2 gridToView,
        float pixelsPerMetre,
        Vector2 centre,
        Color color)
    {
        if (shuttleSystem.GetIFFLabel(grid, self: false, grid.Comp3) is not { } name)
            return;

        var localCentre = grid.Comp2.LocalCenter;
        var distance = DistanceTo((grid.Owner, grid.Comp2), centre);
        var labelText = Loc.GetString("shuttle-console-iff-label", ("name", name), ("distance", $"{distance:0.0}"));

        var mapPosition = transformSystem.GetWorldPosition(grid.Owner);
        var coordinatesText = $"({mapPosition.X:0.0}, {mapPosition.Y:0.0})";

        var labelSize = handle.GetDimensions(font, labelText, 1f);
        var coordinatesSize = handle.GetDimensions(font, coordinatesText, 0.7f);

        // Below the grid, whichever way it's turned.
        var bounds = grid.Comp1.LocalAABB;
        var offsetY = Math.Max(bounds.Height, bounds.Width) * pixelsPerMetre / 1.8f;
        var position = Vector2.Transform(localCentre, gridToView) + new Vector2(0f, offsetY);

        // Normalised rather than clamped, which keeps the direction and doesn't pile labels into the corners.
        var isOffScope = frame.ClampToRim(position, out position);

        var labelPosition = Vector2.Clamp(position - new Vector2(labelSize.X / 2f, 0f), Vector2.Zero, frame.PixelSize - labelSize);
        handle.DrawString(font, labelPosition, labelText, color);

        if (isOffScope)
            return;

        var coordinatesColor = new Color(color.R * 0.8f, color.G * 0.8f, color.B * 0.8f, 0.5f);
        handle.DrawString(font, position - new Vector2(coordinatesSize.X / 2f, -labelSize.Y), coordinatesText, 0.7f, coordinatesColor);
    }

    /// <summary>How far a grid's centre of mass is from the radar's centre, both in the world, as its range rings show it.</summary>
    /// <remarks>Upstream takes the shuttle's position from the centre in the grid's own coordinates, so its distance is wrong for nearly every grid.</remarks>
    public float DistanceTo(Entity<PhysicsComponent> grid, Vector2 centre)
    {
        return Vector2.Distance(centre, Vector2.Transform(grid.Comp.LocalCenter, transformSystem.GetWorldMatrix(grid.Owner)));
    }
}
