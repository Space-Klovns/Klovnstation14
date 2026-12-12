using Content.Server.Wires;
using Content.Shared._KS14.MassDriver;
using Content.Shared._KS14.MassDriver.Components;
using Content.Shared._KS14.MassDriver.EntitySystems;
using Content.Shared.Wires;

namespace Content.Server._KS14.MassDriver.EntitySystems;

/// <summary>
///     The mass driver's security wire. Intact, the driver is not hacked; cutting it hacks the driver, mending
///         restores it, and pulsing it flips the state for <see cref="Delay"/> seconds.
/// </summary>
public sealed partial class MassDriverSecurityWireAction : BaseToggleWireAction
{
    public override Color Color { get; set; } = Color.DarkRed;
    public override string Name { get; set; } = "wire-name-security";

    [DataField("pulseTimeout")]
    private int _pulseTimeout = 30;

    private SharedMassDriverSystem _massDriverSystem = default!;

    public override object? StatusKey => SecurityWireActionKey.Status;
    public override object? TimeoutKey { get; } = SecurityWireActionKey.PulseCancel;
    public override int Delay => _pulseTimeout;

    public override void Initialize()
    {
        base.Initialize();

        _massDriverSystem = EntityManager.System<SharedMassDriverSystem>();
    }

    public override StatusLightState? GetLightState(Wire wire)
    {
        return EntityManager.TryGetComponent(wire.Owner, out MassDriverComponent? driver) && !driver.Hacked
            ? StatusLightState.On
            : StatusLightState.Off;
    }

    /// <param name="setting">True when the wire is intact, which leaves the driver unhacked.</param>
    public override void ToggleValue(EntityUid owner, bool setting)
    {
        if (EntityManager.TryGetComponent(owner, out MassDriverComponent? driver))
            _massDriverSystem.SetHacked((owner, driver), !setting);
    }

    public override bool GetValue(EntityUid owner)
    {
        return EntityManager.TryGetComponent(owner, out MassDriverComponent? driver) && !driver.Hacked;
    }
}
