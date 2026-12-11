using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Elevation;

/// <summary>
///     Something anchored that other things can be on top of: a table, a wall, a set of steps. What is on top of it doesn't
///         collide with it, and a mob on top of it is drawn raised by <see cref="Height"/>.
/// </summary>
/// <remarks>
///     Whether something is on top follows how it got onto the tile (<see cref="KsSharedElevationSystem"/>): placed,
///         thrown, spawned or teleported there it is on top; walked or pushed in along the floor it is not, unless it is
///         already as high (from steps, or the next table) or climbing it. Items are only tracked against surfaces they
///         would collide with, which in practice is walls. Networked, as collisions are predicted from it.
/// </remarks>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsSharedElevationSystem))]
public sealed partial class KsElevationSurfaceComponent : Component
{
    /// <summary>
    ///     How far up something on top of this is drawn, in pixels, 32 to a tile.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Height = 6f;

    /// <summary>
    ///     Nothing gets on top of it by moving across from beside it, even from as high, and something is only ever on top
    ///         of it while its middle is inside the surface's hard fixtures: put there, or there when it was built, and
    ///         not yet out. Walls, which something stuck in should be pulled out of, but not walked along or through.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Solid;

    /// <summary>
    ///     A set of steps: anything that walks onto it is on top of it, however high it is, and from there is as high as
    ///         it is, to walk onto whatever else is no higher: a table, from steps beside it.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Steps;

    /// <summary>
    ///     A slope: rather than as high all over, it rises the way it faces, from nothing at <see cref="RampStart"/> to
    ///         <see cref="Height"/> at the front edge of its tile. Behind <see cref="RampStart"/> the tile is floor.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Ramp;

    /// <summary>
    ///     Where a <see cref="Ramp"/> starts, in tiles from the centre of its tile the way it faces: -0.5 is its back edge,
    ///         0 its middle.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float RampStart = -0.5f;
}
