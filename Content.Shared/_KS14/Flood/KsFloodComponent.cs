using Content.Shared.Actions;

namespace Content.Shared._KS14.Flood;

public enum FloodAbility
{
    Constructor, Carrier, Overseer, Infectors, Builders, View, Hive, Stalker, Vanguard,
}

public sealed partial class KsFloodActionEvent : InstantActionEvent
{
    [DataField(required: true)]
    public FloodAbility Ability;
}

public sealed partial class KsFloodOrderEvent : WorldTargetActionEvent;
