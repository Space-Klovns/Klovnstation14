using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Weapons.Melee;

/// <summary>
/// The wide swing is held: pressing it marks where the swing starts, and letting go sweeps from there to where it is
///     aimed then, hitting everything in between for extra damage.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class KsSweepComboComponent : Component
{
    /// <summary>
    /// The narrowest a sweep can be; a swing let go closer to where it started than this is a plain wide swing.
    /// </summary>
    [DataField, AutoNetworkedField]
    public Angle MinArc = Angle.FromDegrees(20);

    /// <summary>
    /// The widest a sweep can be; aiming further round sweeps only this far.
    /// </summary>
    [DataField, AutoNetworkedField]
    public Angle MaxArc = Angle.FromDegrees(180);

    /// <summary>
    /// Damage of a sweep, as a multiple of the weapon's wide swing.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float DamageMultiplier = 2f;

    /// <summary>
    /// World direction the held swing started from, or null when none is held.
    /// </summary>
    [DataField, AutoNetworkedField]
    public Angle? SweepStart;

    /// <summary>
    /// The sweep just dealt, kept until the attack's swing animation takes it.
    /// </summary>
    [ViewVariables]
    public (Angle Centre, Angle Arc)? PendingSweep;
}

/// <summary>
/// Raised by a client when it starts holding a <see cref="KsSweepComboComponent"/> weapon's wide swing.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsSweepStartEvent(NetEntity weapon, NetCoordinates coordinates) : EntityEventArgs
{
    public readonly NetEntity Weapon = weapon;

    /// <summary>
    /// Where the swing was aimed when it was pressed.
    /// </summary>
    public readonly NetCoordinates Coordinates = coordinates;
}
