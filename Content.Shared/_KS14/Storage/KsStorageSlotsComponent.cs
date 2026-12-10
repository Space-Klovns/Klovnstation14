using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Storage;

/// <summary>
///     Shows some of the entity's item slots in a row above its storage grid, as the medical chest rig's jug holders.
///         The slots themselves, with what they accept, are ordinary <c>ItemSlots</c>; this only says which to show and where.
///         An item in one is used from the open storage window like any stored item.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsStorageSlotsComponent : Component
{
    [DataField(required: true)]
    public List<KsStorageSlotEntry> Slots = new();
}

[DataDefinition, Serializable, NetSerializable]
public sealed partial class KsStorageSlotEntry
{
    /// <summary>
    ///     The <c>ItemSlots</c> slot id.
    /// </summary>
    [DataField(required: true)]
    public string Slot = string.Empty;

    /// <summary>
    ///     The storage grid column the slot's item is drawn from.
    /// </summary>
    [DataField]
    public int Column;
}

/// <summary>
///     The player clicked an item in one of a storage's shown slots: take it with an empty hand, otherwise use the held
///         item on it, as clicking a stored item does.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsStorageInteractWithSlotItemEvent(NetEntity storage, NetEntity item) : EntityEventArgs
{
    public readonly NetEntity Storage = storage;
    public readonly NetEntity Item = item;
}

/// <summary>
///     The player clicked the slot row with something in hand: put it in the first slot that takes it.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsStorageInsertIntoSlotEvent(NetEntity storage) : EntityEventArgs
{
    public readonly NetEntity Storage = storage;
}
