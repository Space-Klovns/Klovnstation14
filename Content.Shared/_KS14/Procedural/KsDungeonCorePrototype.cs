using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Procedural;

/// <summary>
///     The layout of a dungeon's structural core (<see cref="KsCoreDunGen"/>): a square of its own, with slots for core
///         rooms and slots for the connector rooms that are the only ways in. Core-local tile coordinates, origin at the
///         core's centre; bounds are exclusive of their right and top, as room packs are.
/// </summary>
[Prototype]
public sealed partial class KsDungeonCorePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    ///     The core is the square of tiles <c>[-HalfExtent, HalfExtent)</c> on both axes, centred on the preset's
    ///         <c>ksCoreHole</c>, which must be at least as big.
    /// </summary>
    [DataField(required: true)]
    public int HalfExtent;

    [DataField(required: true)]
    public List<KsDungeonCoreRoomSlot> Rooms = new();

    /// <summary>
    ///     Where connector rooms may go; each is flush with the square's edge on its <see cref="KsDungeonCoreConnectorSlot.Outward"/> side.
    /// </summary>
    [DataField(required: true)]
    public List<KsDungeonCoreConnectorSlot> Connectors = new();
}

public enum KsDungeonCoreRoomRole : byte
{
    None,

    /// <summary>
    ///     The core's generator room: at most one slot; filled from the layer's generator rooms first.
    /// </summary>
    Generator,
}

[DataDefinition]
public sealed partial class KsDungeonCoreRoomSlot
{
    [DataField(required: true)]
    public Box2i Bounds;

    [DataField]
    public KsDungeonCoreRoomRole Role = KsDungeonCoreRoomRole.None;
}

[DataDefinition]
public sealed partial class KsDungeonCoreConnectorSlot
{
    [DataField(required: true)]
    public Box2i Bounds;

    /// <summary>
    ///     The side of the slot on the core's edge; the connector's outer door goes beyond it.
    /// </summary>
    [DataField(required: true)]
    public Direction Outward;
}
