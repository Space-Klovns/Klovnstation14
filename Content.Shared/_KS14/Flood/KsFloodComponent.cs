using Content.Shared.Actions;
using Content.Shared.Roles.Components;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Flood;

[RegisterComponent, NetworkedComponent]
public sealed partial class KsFloodComponent : Component;

[RegisterComponent, NetworkedComponent]
public sealed partial class KsFloodRoleComponent : BaseMindRoleComponent;

public enum FloodAbility
{
    Constructor, Carrier, Overseer, Rupture, Infectors, Builders, Floor, Growth, Wall, Door, Membrane, Spores,
}

public sealed partial class KsFloodActionEvent : InstantActionEvent
{
    [DataField(required: true)]
    public FloodAbility Ability;
}

public sealed partial class KsFloodResistEvent : InstantActionEvent;

[Serializable, NetSerializable]
public enum KsFloodVisuals : byte
{
    Second,
    Third,
    Fourth,
}
