using System.Numerics;
using Content.Shared.Damage;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Power.PTL;

[RegisterComponent, AutoGenerateComponentPause, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class PtlComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Active = false;

    [DataField, AutoNetworkedField]
    public double SpesosHeld = 0f;

    [DataField]
    public double SpesosMultiplier = 1.0;

    [DataField]
    public double MinShootPower = 1e6; // 1 MJ

    /// <summary>
    ///     Time between shots, set from the window between <see cref="MinShootDelay"/> and <see cref="MaxShootDelay"/>.
    /// </summary>
    [DataField, AutoNetworkedField]
    public TimeSpan ShootDelay = TimeSpan.FromSeconds(10);

    [DataField, AutoNetworkedField]
    public TimeSpan MinShootDelay = TimeSpan.FromSeconds(2);

    [DataField, AutoNetworkedField]
    public TimeSpan MaxShootDelay = TimeSpan.FromSeconds(10);

    [DataField, AutoNetworkedField]
    public bool ReversedFiring = false;

    [DataField]
    public Vector2 ShootOffset = new(0, -1);

    /// <summary>
    ///     When the radiation of the last shot ends. Not shifted by a pause: the timer that ends it runs on through one,
    ///         and would find this still in the future.
    /// </summary>
    [ViewVariables]
    public TimeSpan RadiationResetAt = TimeSpan.Zero;

    [ViewVariables(VVAccess.ReadOnly)]
    [AutoPausedField]
    public TimeSpan NextShotAt = TimeSpan.Zero;

    /// <summary>
    ///     What a shot does per megajoule of charge, before <see cref="DamageMultiplier"/>.
    /// </summary>
    [DataField]
    public DamageSpecifier BaseBeamDamage = new();

    [DataField]
    public float DamageMultiplier = 2.0f;

    /// <summary>
    ///     The most damage a shot does in total, whatever the charge.
    /// </summary>
    [DataField]
    public float MaxBeamDamage = 300f;

    /// <summary>
    ///     Amount of power required to start emitting radiation and blinding people that come nearby
    /// </summary>
    [DataField] public double PowerEvilThreshold = 10; // 10 MJ;
}
