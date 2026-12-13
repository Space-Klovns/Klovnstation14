using Content.Shared.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Procedural;

/// <summary>
///     A connector room: an ordinary <c>dungeonRoom</c> with its two doors fixed, one leading out of the core and one
///         into it. Placed only by <see cref="KsCoreDunGen"/>, never in an ordinary room slot, so its room carries a
///         connector tag and no theme's normal one.
/// </summary>
[Prototype]
public sealed partial class KsDungeonConnectorRoomPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public ProtoId<DungeonRoomPrototype> Room;

    /// <summary>
    ///     The door out of the core.
    /// </summary>
    [DataField(required: true)]
    public KsConnectorDoor Outer = new();

    /// <summary>
    ///     The door into the core.
    /// </summary>
    [DataField(required: true)]
    public KsConnectorDoor Inner = new();
}

/// <summary>
///     A door of a connector room, on the room as drawn (unrotated): the exterior tile beyond the edge tile
///         <see cref="Offset"/> along side <see cref="Side"/>, counted from the left on the north and south sides and
///         from the bottom on the east and west ones. Never a corner.
/// </summary>
[DataDefinition]
public sealed partial class KsConnectorDoor
{
    [DataField(required: true)]
    public Direction Side;

    [DataField(required: true)]
    public int Offset;
}
