using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Labels;

/// <summary>
///     Lets a machine's interface relabel whatever is in one of its item slots, as the ChemMaster does its beaker.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsSlotLabelerComponent : Component
{
    /// <summary>
    ///     The item slot whose contents get relabelled.
    /// </summary>
    [DataField(required: true)]
    public string Slot = string.Empty;

    /// <summary>
    ///     The longest label this machine writes.
    /// </summary>
    [DataField]
    public int MaxLength = 50;
}

/// <summary>
///     Sets the label of the item in the machine's <see cref="KsSlotLabelerComponent.Slot"/>. Null or empty removes it.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsSlotLabelerSetLabelMessage(string? label) : BoundUserInterfaceMessage
{
    public readonly string? Label = label;

    /// <summary>
    ///     <see cref="Label"/> as the item gets it: trimmed, and null when there is nothing in it.
    /// </summary>
    public string? NormalizedLabel => string.IsNullOrWhiteSpace(Label) ? null : Label.Trim();
}

/// <summary>
///     Raised on the machine after it relabelled the item in its slot, so its interface can refresh.
/// </summary>
[ByRefEvent]
public readonly record struct KsSlotLabelChangedEvent(EntityUid Item);
