using Content.Server.Wires;
using Content.Shared._KS14.MassDriver;
using Content.Shared._KS14.MassDriver.Components;
using Content.Shared._KS14.MassDriver.EntitySystems;
using Content.Shared.Wires;

namespace Content.Server._KS14.MassDriver.EntitySystems;

public sealed partial class MassDriverSecurityWireAction : ComponentWireAction<MassDriverComponent>
{
    public override Color Color { get; set; } = Color.DarkRed;
    public override string Name { get; set; } = "wire-name-security";

    [DataField("pulseTimeout")]
    private int _pulseTimeout = 30;

    private SharedMassDriverSystem _massDriverSystem = default!;

    public override void Initialize()
    {
        base.Initialize();

        _massDriverSystem = EntityManager.System<SharedMassDriverSystem>();
    }

    public override StatusLightState? GetLightState(Wire wire, MassDriverComponent component) => component.Hacked ? StatusLightState.Off : StatusLightState.On;
    public override object StatusKey => SecurityWireActionKey.Status;

    public override bool Cut(EntityUid user, Wire wire, MassDriverComponent component)
    {
        WiresSystem.TryCancelWireAction(wire.Owner, PulseTimeoutKey.Key);
        _massDriverSystem.SetHacked((wire.Owner, component), true);

        return true;
    }

    public override bool Mend(EntityUid user, Wire wire, MassDriverComponent component)
    {
        _massDriverSystem.SetHacked((wire.Owner, component), false);

        return true;
    }

    public override void Pulse(EntityUid user, Wire wire, MassDriverComponent component)
    {
        _massDriverSystem.SetHacked((wire.Owner, component), true);
        WiresSystem.StartWireAction(wire.Owner, _pulseTimeout, PulseTimeoutKey.Key, new TimedWireEvent(AwaitPulseCancel, wire));
    }

    public override void Update(Wire wire)
    {
        if (!IsPowered(wire.Owner))
            WiresSystem.TryCancelWireAction(wire.Owner, PulseTimeoutKey.Key);
    }

    private void AwaitPulseCancel(Wire wire)
    {
        if (!wire.IsCut
            && EntityManager.TryGetComponent<MassDriverComponent>(wire.Owner, out var driver))
            _massDriverSystem.SetHacked((wire.Owner, driver), false);
    }

    private enum PulseTimeoutKey : byte
    {
        Key
    }
}
