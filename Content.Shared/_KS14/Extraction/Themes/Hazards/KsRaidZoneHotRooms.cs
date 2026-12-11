using Content.Shared.EntityTable;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes.Hazards;

/// <summary>
///     Rooms soaked in radiation in each group of a zone.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidZoneHotRooms
{
    [DataField]
    public int MinPerGroup = 1;

    [DataField]
    public int MaxPerGroup = 2;

    [DataField(required: true)]
    public EntProtoId Source;

    [DataField]
    public int SourcesPerRoom = 1;

    [DataField(required: true)]
    public ProtoId<EntityTablePrototype> Loot;

    [DataField]
    public int LootRolls = 3;

    [DataField]
    public EntProtoId? DoorSign;

    [DataField]
    public int MinFreeTiles = 12;

    /// <summary>
    ///     A hazard light mounted on the nearest free wall tile within two of the outside of each hot room door; null places none. It is
    ///         switched on and fed by the power bus, so it goes out with the plant. Drawn from no random stream.
    /// </summary>
    [DataField]
    public EntProtoId? HazardLight;
}
