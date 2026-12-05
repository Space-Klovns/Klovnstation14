using Content.Shared.EntityTable;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes;

/// <summary>
///     What a <see cref="KsRaidRoomTable"/> puts in a room, which says what the spawns are counted as.
/// </summary>
public enum KsRaidRoomTableKind : byte
{
    /// <summary>
    ///     Loot.
    /// </summary>
    Item,

    /// <summary>
    ///     Light that needs no power, never counted as loot. Use anchored structures, not items.
    /// </summary>
    Light,
}

/// <summary>
///     One table rolled in every room of a zone (<see cref="KsRaidZone.RoomTables"/>), each spawn on a free tile of the
///         room.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidRoomTable
{
    [DataField(required: true)]
    public ProtoId<EntityTablePrototype> Table;

    /// <summary>
    ///     How many times the table is rolled per room.
    /// </summary>
    [DataField]
    public int Rolls = 1;

    [DataField]
    public KsRaidRoomTableKind Kind = KsRaidRoomTableKind.Item;
}
