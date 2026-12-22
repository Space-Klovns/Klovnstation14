using Content.Shared.Actions;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Flood;

public enum FloodAbility
{
    Constructor, Carrier, Overseer, Rupture, Infectors, Builders, Floor, Growth, Wall, Door, Membrane, Spores, Reanimate, View, Hive, Stalker, Vanguard,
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

public sealed partial class KsFloodOrderEvent : WorldTargetActionEvent;
