using System.Numerics;
using Content.Shared.Damage;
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

    /// <summary>
    ///     How close, in metres, a standing mob it carries must be pressed to pin it against what stops it, and stop the hull.
    /// </summary>
    [DataField]
    public float WallPinGap = 0.05f;

    /// <summary>
    ///     How far, in metres, the hull must back off a mob it pins against something to let it go.
    /// </summary>
    [DataField]
    public float WallReleaseGap = 0.2f;

    /// <summary>
    ///     How long breaking free from being pressed against something takes.
    /// </summary>
    [DataField]
    public TimeSpan WallEscapeTime = TimeSpan.FromSeconds(3);

    /// <summary>
    ///     How long after breaking free a mob can't be pinned against something again, to step aside.
    /// </summary>
    [DataField]
    public TimeSpan EscapeGraceTime = TimeSpan.FromSeconds(2);

    /// <summary>
    ///     How often a mob pinned against something takes <see cref="WallDamage"/>.
    /// </summary>
    [DataField]
    public TimeSpan DamageInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     Dealt every <see cref="DamageInterval"/> to a mob pressed against something, if any. Never interrupts its escape.
    /// </summary>
    [DataField]
    public DamageSpecifier? WallDamage;

    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan? RestSince;

    /// <summary>
    ///     Where the hull was, relative to its parent, when <see cref="RestSince"/> began. A hull turning on the spot
    ///         has no speed, but it is not at rest: moving past the release distance or angle from here starts the wait
    ///         again.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public (Vector2 Position, Angle Rotation)? RestPose;

    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan NextCheck;
}
