using Content.Shared.Inventory;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Klovnmed.OrganSlotBlock;

/// <summary>
///     On an organ that leaves its body nothing to wear something on, as a chainsaw for an arm leaves no hand for gloves.
///         While attached, nothing is equipped in <see cref="Slots"/>, and what was there comes off.
/// </summary>
[RegisterComponent, NetworkedComponent]
[Access(typeof(KsOrganSlotBlockSystem))]
public sealed partial class KsOrganSlotBlockComponent : Component
{
    [DataField(required: true)]
    public SlotFlags Slots = SlotFlags.NONE;
}
