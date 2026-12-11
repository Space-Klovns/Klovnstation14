using Content.Shared.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes.Power;

/// <summary>
///     Which district the core's connector rooms belong to, for the district power grid.
/// </summary>
public enum KsRaidConnectorDistrict : byte
{
    /// <summary>
    ///     The core's: its connector gates follow the core's relay.
    /// </summary>
    Core,

    /// <summary>
    ///     The belt's: blacking out the belt darkens the core's connector gates.
    /// </summary>
    Belt,
}

/// <summary>
///     The district power grid of a raid (<see cref="KsRaidPowerSettings.Grid"/>): one real chain per district (the core,
///         the belt, each sector), generator to high-voltage trunk to substation to area power receiver to bus relay,
///         and each district's bus loads follow their own district's relay. Null in the settings: one bus for the map.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidPowerGridSettings
{
    /// <summary>
    ///     The high-voltage cable of the trunk from the generator to every district's strip.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId TrunkCable;

    /// <summary>
    ///     The trunk's last tile before a district's substation, on bare plating inside the strip's room, where a
    ///         saboteur can reach it; the trunk cable if null, with its last tile under the floor.
    /// </summary>
    [DataField]
    public EntProtoId? LeadCable;

    /// <summary>
    ///     The medium-voltage cable between a strip's substation and its area power receiver.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId FeederCable;

    [DataField(required: true)]
    public EntProtoId Substation;

    /// <summary>
    ///     Wall-mounted in each strip, facing away from the wall.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Apc;

    /// <summary>
    ///     Every district's bus relay but the core's, which is <see cref="KsRaidPowerSettings.Injector"/>.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Relay;

    /// <summary>
    ///     Hung beside each door of a strip's room outside the core; none if null.
    /// </summary>
    [DataField]
    public EntProtoId? RoomSign;

    /// <summary>
    ///     The special room (a dungeon room placed by id) every district but the core's keeps its strip in: the raid asks
    ///         the dungeon for one in each sector and one in the belt, and a strip stands against the wall opposite the
    ///         room's one door. None if null: a strip goes in the farthest room of its district that has space.
    /// </summary>
    [DataField]
    public ProtoId<DungeonRoomPrototype>? PowerRoom;

    [DataField]
    public KsRaidConnectorDistrict ConnectorDistrict = KsRaidConnectorDistrict.Core;

    /// <summary>
    ///     How long after a remote switch (<c>KsRaidPowerSystem.TrySwitchPower</c>) a district's bus coming round still
    ///         counts as the switch's doing: the chain's two batteries drain and fill before the bus follows the
    ///         generator (4.5 s down at the live battery sizes in the slowest district, measured; 3 ticks up), so this
    ///         is that with a margin. A low draw drains slowest: the relay alone asks 2 kW of its 10 kJ.
    /// </summary>
    [DataField]
    public TimeSpan RemoteSwitchWindow = TimeSpan.FromSeconds(6);

    /// <summary>
    ///     Not yet: one low-voltage network per district, fed by its own area power receiver.
    /// </summary>
    [DataField]
    public bool SplitLowVoltage;

    /// <summary>
    ///     Not yet: how many area power receivers each district gets when its low-voltage network is split.
    /// </summary>
    [DataField]
    public int ApcsPerDistrict = 1;
}
