using Robust.Shared.GameStates;

namespace Content.Shared._KS14.InventoryRequiresOrgan;

/// <summary>
///     On an organ that leaves its body nothing to wear some things on, as a chainsaw for an arm leaves no hand for
///         gloves. While it is attached to a body with <see cref="InventoryRequiresOrganComponent"/>, nothing is equipped
///         in <see cref="Slots"/>, and what was there comes off.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class OrganBlocksInventoryComponent : Component
{
    /// <summary>
    ///     Inventory slot IDs it blocks.
    /// </summary>
    [DataField(required: true)]
    [ViewVariables(VVAccess.ReadOnly)]
    public List<string> Slots = [];
}
