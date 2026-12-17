using Content.Shared.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Procedural;

/// <summary>
///     A room <c>PrefabDunGen</c> places exactly once, in a slot of its preset in <see cref="Region"/>, whatever its room
///         whitelist (<see cref="Content.Shared.Procedural.DungeonGenerators.PrefabDunGen.KsSpecialRooms"/>). The room
///         is placed as drawn, turned only as its rules allow, with the doors it declares.
/// </summary>
[DataDefinition]
public sealed partial class KsSpecialRoomRequest
{
    [DataField(required: true)]
    public ProtoId<DungeonRoomPrototype> Room;

    [DataField]
    public KsSpecialRoomRegion Region = KsSpecialRoomRegion.Any;

    /// <summary>
    ///     With <see cref="KsSpecialRoomRegion.Outer"/> on a preset with sectors: only a slot in this quarter of the
    ///         preset (0 to 3, as <see cref="Content.Shared.Procedural.KsDungeonSectors.AreaAt"/> numbers the sectors,
    ///         judged on the preset as drawn, before it is turned). The preset is turned as a whole, so one request
    ///         for each quarter puts one room in each sector of the map, whichever way round it comes out. -1: any.
    /// </summary>
    [DataField]
    public int Quarter = -1;
}

/// <summary>
///     Which of a preset's room pack slots a special room may take, judged on the preset as drawn.
/// </summary>
public enum KsSpecialRoomRegion : byte
{
    /// <summary>
    ///     Any slot.
    /// </summary>
    Any,

    /// <summary>
    ///     A slot not touching the preset's belt (<see cref="DungeonPresetPrototype.KsBelt"/>), or any slot of a preset
    ///         with no belt.
    /// </summary>
    Outer,

    /// <summary>
    ///     A slot inside the belt's square and clear of its core hole. None on a preset with no belt.
    /// </summary>
    Belt,
}
