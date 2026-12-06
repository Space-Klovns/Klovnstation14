using Content.Shared._KS14.Procedural;

namespace Content.Shared.Procedural;

// Same-folder partial of DungeonRoomPrototype (CONTRIBUTING §3): the rules a mapper sets on a room. Every field is null
// on a stock room, and a null field constrains nothing. Nothing reads them yet but KsRoomRules.
public sealed partial class DungeonRoomPrototype
{
    /// <summary>
    ///     The room's only doors, on the room as drawn (as <c>ksDungeonConnectorRoom</c>'s). Null: generators choose.
    /// </summary>
    [DataField]
    public List<KsConnectorDoor>? KsDoors;

    /// <summary>
    ///     Without <see cref="KsDoors"/>: the sides, as drawn, a door may be on. Null: any.
    /// </summary>
    [DataField]
    public List<Direction>? KsDoorSides;

    /// <summary>
    ///     Without <see cref="KsDoors"/>: the most doors the room gets. Null: no cap of its own.
    /// </summary>
    [DataField]
    public int? KsMaxDoors;

    /// <summary>
    ///     The quarter turns (0-3, anticlockwise) the room may be placed at. Null: any.
    /// </summary>
    /// <remarks>
    ///     Only <c>PrefabDunGen</c> honours it, and counts the turn within the room's pack, which is itself placed turned:
    ///         it fixes the room's orientation in its pack, not on the map. <c>KsCoreDunGen</c>'s core rooms and
    ///         <c>KsSectorDunGen</c>'s gate rooms ignore it.
    /// </remarks>
    [DataField]
    public List<int>? KsTurns;

    /// <summary>
    ///     What a raid may add to the room. Null: everything.
    /// </summary>
    [DataField]
    public KsRoomFill? KsFill;
}
