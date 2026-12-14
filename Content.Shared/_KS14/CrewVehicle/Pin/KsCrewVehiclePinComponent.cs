using Robust.Shared.GameStates;

namespace Content.Shared._KS14.CrewVehicle.Pin;

/// <summary>
///     A crew vehicle that pins a person lying under it while it is at rest: they can't move, crawl or stand until the
///         hull moves, they are dragged out, or they resist their way out.
/// </summary>
/// <remarks>
///     Not networked: the pin is decided by the server and reaches players through <see cref="KsCrewVehiclePinnedComponent"/>.
/// </remarks>
[RegisterComponent, AutoGenerateComponentPause, UnsavedComponent]
[Access(typeof(KsCrewVehiclePinSystem))]
public sealed partial class KsCrewVehiclePinComponent : Component
{
    /// <summary>
    ///     The hull fixture whose shape is the footprint.
    /// </summary>
    [DataField]
    public string Fixture = "fix1";

    /// <summary>
    ///     How far, in metres, in from the footprint's edge a mob's centre must be to be pinned.
    /// </summary>
    [DataField]
    public float FootprintMargin = 0.2f;

    /// <summary>
    ///     The speed, in m/s, at or under which the hull counts as at rest.
    /// </summary>
    [DataField]
    public float RestSpeed = 0.1f;

    /// <summary>
    ///     How long the hull must have been at rest before it pins anyone.
    /// </summary>
    [DataField]
    public TimeSpan RestTime = TimeSpan.FromSeconds(0.5);

    /// <summary>
    ///     How often a resting hull looks for someone under it.
    /// </summary>
    [DataField]
    public TimeSpan CheckInterval = TimeSpan.FromSeconds(0.25);

    /// <summary>
    ///     How far, in metres, the hull may move from where it was when it pinned someone before they are let go.
    /// </summary>
    [DataField]
    public float MoveReleaseDistance = 0.1f;

    /// <summary>
    ///     How far the hull may turn from where it was when it pinned someone before they are let go.
    /// </summary>
    [DataField]
    public Angle MoveReleaseAngle = Angle.FromDegrees(5);

    /// <summary>
    ///     How long breaking free from under the hull takes.
    /// </summary>
    [DataField]
    public TimeSpan UnderEscapeTime = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     Damage taken at once, while breaking free, that interrupts it.
    /// </summary>
    [DataField]
    public float EscapeBreakDamage = 1f;

    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan? RestSince;

    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan NextCheck;
}
