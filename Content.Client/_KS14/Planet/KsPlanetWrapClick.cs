using Content.Shared._KS14.Planet;
using Robust.Shared.Map;

namespace Content.Client._KS14.Planet;

/// <summary>
///     Where a point past the edge of a wrapping planet really is: what is drawn there stands one planet's width across.
/// </summary>
public static class KsPlanetWrapClick
{
    /// <summary>
    ///     The point a point past a wrapping planet's edge shows, or false if it is on the planet, or not on one.
    /// </summary>
    public static bool TryWrap(IEntityManager entities, MapCoordinates coordinates, out MapCoordinates wrapped)
    {
        wrapped = coordinates;

        if (coordinates.MapId == MapId.Nullspace ||
            !entities.TryGetComponent<KsPlanetComponent>(entities.System<SharedMapSystem>().GetMapOrInvalid(coordinates.MapId), out var planet) ||
            !planet.Wrap)
        {
            return false;
        }

        var half = (System.Numerics.Vector2) planet.Size / 2f;
        var position = coordinates.Position;

        if (position.X >= -half.X && position.X < half.X && position.Y >= -half.Y && position.Y < half.Y)
            return false;

        var x = Mod(position.X + half.X, planet.Size.X) - half.X;
        var y = Mod(position.Y + half.Y, planet.Size.Y) - half.Y;
        wrapped = new MapCoordinates(new System.Numerics.Vector2(x, y), coordinates.MapId);
        return true;
    }

    private static float Mod(float value, float size)
    {
        var mod = value % size;
        return mod < 0f ? mod + size : mod;
    }
}
