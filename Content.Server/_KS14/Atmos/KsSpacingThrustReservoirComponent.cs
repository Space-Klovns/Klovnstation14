using System.Numerics;
using Content.Server.Atmos.EntitySystems;

namespace Content.Server._KS14.Atmos;

/// <summary>
///     On a grid: the momentum still owed to it for the gas it has lost (or gained), in grid-local space. Added when it
///         starts leaking, removed once it has all been paid out (<see cref="AtmosphereSystem"/>).
/// </summary>
[RegisterComponent, UnsavedComponent]
[Access(typeof(AtmosphereSystem))]
public sealed partial class KsSpacingThrustReservoirComponent : Component
{
    /// <summary>
    ///     Outstanding impulse, in newton-seconds.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Vector2 LinearImpulse;

    /// <summary>
    ///     Outstanding angular impulse about the grid's *origin* (not its centre of mass), in newton-second-tiles.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public float AngularImpulseAboutOrigin;

    /// <summary>
    ///     Seconds since this reservoir last paid anything out. The drain works against this rather than against a
    ///         single frame, so frames skipped for being too small to bother with are not lost time.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public float UnpaidTime;
}
