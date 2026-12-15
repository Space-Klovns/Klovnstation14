using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Elevation;

/// <summary>
///     On an item or a climber: the surfaces on its tile it is on top of, and those it is stepping off. Added the first
///         time it is on top of one, by <see cref="KsSharedElevationSystem"/>, and kept, empty, after.
/// </summary>
/// <remarks>
///     <para>
///         Not saved with a map: whatever is on a surface when a map initialises is put on top of it again then.
///     </para>
///     <para>
///         Its lists may still hold a surface deleted before the server's queued refresh of its tile has run: they
///             are networked by <see cref="KsElevationComponentState"/>, which leaves deleted ones out.
///     </para>
/// </remarks>
[RegisterComponent, NetworkedComponent, UnsavedComponent]
[Access(typeof(KsSharedElevationSystem))]
public sealed partial class KsElevationComponent : Component
{
    /// <summary>
    ///     The surfaces it is on top of: it doesn't collide with them, and a mob is drawn raised.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public List<EntityUid> Above = new();

    /// <summary>
    ///     Surfaces it was on top of and has moved off, but still overlaps the edge of. It doesn't collide with them until
    ///         it is clear, so stepping down off a table doesn't bounce it off. Never a
    ///         <see cref="KsElevationSurfaceKind.Solid"/> one, which collides again as soon as it is out of it.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public List<EntityUid> Leaving = new();

    /// <summary>
    ///     The highest <see cref="KsElevationSurfaceComponent.Height"/> of <see cref="Above"/>, in pixels: how far up a mob
    ///         is drawn, and how high it already is when it moves onto the next surface. Anything up this high walks onto
    ///         a surface no higher without colliding with it.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public float Height;
}

/// <summary>
///     What is sent of a <see cref="KsElevationComponent"/>: surfaces since deleted are left out.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsElevationComponentState(List<NetEntity> above, List<NetEntity> leaving, float height) : ComponentState
{
    public List<NetEntity> Above = above;
    public List<NetEntity> Leaving = leaving;
    public float Height = height;
}

/// <summary>
///     Raised on an entity when prediction or the server changed its <see cref="KsElevationComponent"/>, and on the
///         client when a state for it is applied, which may be before the entity is initialised (one only now sent).
/// </summary>
/// <remarks>
///     Raised while applying state too: a handler must not change networked state.
/// </remarks>
[ByRefEvent]
public record struct KsElevationChangedEvent;
