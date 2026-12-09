using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Elevation;

/// <summary>
///     On an item or a climber: the surfaces on its tile it is on top of, and those it is under. Added the first time it
///         is either, by <see cref="KsSharedElevationSystem"/>, and kept, empty, after.
/// </summary>
/// <remarks>
///     Not saved with a map: whatever is on a table when a map loads is put on top of it again then.
/// </remarks>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true)]
[Access(typeof(KsSharedElevationSystem))]
public sealed partial class KsElevationComponent : Component
{
    /// <summary>
    ///     The surfaces it is on top of: it is drawn over them, and doesn't collide with them.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public List<EntityUid> Above = new();

    /// <summary>
    ///     The surfaces it is under, drawn under them.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public List<EntityUid> Below = new();

    /// <summary>
    ///     Surfaces it was on top of and has moved off, but still overlaps the edge of. It is drawn over them and doesn't
    ///         collide with them until it is clear, so stepping down off a table, or being pulled out of a wall, doesn't
    ///         bounce it off.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public List<EntityUid> Leaving = new();

    /// <summary>
    ///     Surfaces beside it that it is close enough to overlap and lower than, so drawn under them: a table it walks up
    ///         against is drawn over it until it has climbed the steps up to it. Only for what such a surface would stop.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public List<EntityUid> Behind = new();

    /// <summary>
    ///     The highest <see cref="KsElevationSurfaceComponent.Height"/> of <see cref="Above"/>, in pixels: how far up it is
    ///         drawn, and how high it already is when it moves onto the next surface. Anything up this high walks onto a
    ///         surface no higher without colliding with it.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public float Height;
}

/// <summary>
///     Raised on an entity when prediction or the server changed its <see cref="KsElevationComponent"/>.
/// </summary>
[ByRefEvent]
public record struct KsElevationChangedEvent;
