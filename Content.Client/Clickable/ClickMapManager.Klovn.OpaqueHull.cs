using System.Numerics;
using Content.Client._KS14.Mirror;
using Robust.Client.Graphics;
using Robust.Shared.Graphics.RSI;

namespace Content.Client.Clickable;

internal sealed partial class ClickMapManager
{
    public Vector2[]? BuildOpaqueHull(Texture texture)
    {
        if (!_textureMaps.TryGetValue(texture, out var clickMap))
            return null;

        return KsMirrorMath.BuildOpaqueHull(clickMap.Size, 1, (_, x, y) => clickMap.IsOccluded(x, y));
    }

    public Vector2[]? BuildOpaqueHull(RSI rsi, RSI.StateId state, RsiDirection direction)
    {
        if (!_rsiMaps.TryGetValue(rsi, out var rsiData) ||
            !rsiData.Offsets.TryGetValue(state, out var directions) ||
            directions.Length <= (int)direction)
            return null;

        var frames = directions[(int)direction];
        return KsMirrorMath.BuildOpaqueHull(rsi.Size, frames.Length, (frame, x, y) => rsiData.ClickMap.IsOccluded(new Vector2i(x, y) + frames[frame]));
    }
}

public partial interface IClickMapManager
{
    /// <summary>
    ///     The convex hull of the pixels of a texture that aren't see-through, in metres from its centre, Y up. Not
    ///         cached: keep the result.
    /// </summary>
    /// <returns>Null if the texture's pixels aren't known, an empty array if none of them can be seen.</returns>
    Vector2[]? BuildOpaqueHull(Texture texture);

    /// <summary>
    ///     As <see cref="BuildOpaqueHull(Texture)"/>, over every animation frame of one direction of an RSI state, so
    ///         the result doesn't change as the state animates.
    /// </summary>
    Vector2[]? BuildOpaqueHull(RSI rsi, RSI.StateId state, RsiDirection direction);
}
