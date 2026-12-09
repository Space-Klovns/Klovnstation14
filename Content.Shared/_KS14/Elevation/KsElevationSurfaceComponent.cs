using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Elevation;

/// <summary>
///     Something anchored that other things can be on top of, or under: a table, a wall, a set of steps. What is on top of
///         it is drawn over it, raised by <see cref="Height"/>, and doesn't collide with it; what is under it is drawn under
///         it.
/// </summary>
/// <remarks>
///     Which of the two something is follows how it got onto the tile (<see cref="KsSharedElevationSystem"/>): placed,
///         thrown, spawned or teleported there it is on top; pushed or pulled in along the floor it is under, unless it
///         is already as high or can step up this high (<see cref="KsStepHeightComponent"/>); there first, and this built
///         over it, it is under. Networked, as collisions are predicted from it.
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
    ///     Nothing can be under it, and nothing gets on top of it by moving across from beside it, even from as high: only
    ///         by being put there, or by being there when it was built. Walls, which something stuck in should be seen
    ///         and pulled out of, but not walked along.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Solid;

    /// <summary>
    ///     A set of steps: anything that walks onto it is on top of it, however high it is, and from there is as high as
    ///         it is, to walk onto whatever else is no higher: a table, from steps beside it. Nothing is under it.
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
