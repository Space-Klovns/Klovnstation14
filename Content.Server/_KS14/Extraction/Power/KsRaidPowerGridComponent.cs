namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     On a raid map with a power grid (<c>KsRaidPowerSettings.Grid</c>): its districts, and the strip of machines each
///         one's power runs through. Raid maps are never saved, so none of this is a <c>[DataField]</c>.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsRaidPowerGridSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class KsRaidPowerGridComponent : Component
{
    /// <summary>
    ///     The district of every tile of the facility's grid (<see cref="KsRaidDistricts"/>).
    /// </summary>
    [ViewVariables]
    public Dictionary<Vector2i, int> DistrictOfTile = new();

    /// <summary>
    ///     The district whose low-voltage network each tile's cable belongs to: <see cref="DistrictOfTile"/>, except that a
    ///         stretch of a district cut off from its strip by other districts' tiles (a bulkhead gate across the belt) takes
    ///         its neighbour's, so every stretch can be joined to a strip. Set when the low-voltage cable is split.
    /// </summary>
    [ViewVariables]
    public Dictionary<Vector2i, int> LowVoltageDistrictOfTile = new();

    /// <summary>
    ///     The strip of each district that has one, by district; a district without one follows the core's.
    /// </summary>
    [ViewVariables]
    public Dictionary<int, KsRaidStrip> Strips = new();

    /// <summary>
    ///     The tiles every strip takes, its lead tile included: what nothing else is put on.
    /// </summary>
    [ViewVariables]
    public HashSet<Vector2i> ReservedTiles = new();

    /// <summary>
    ///     Every tile the high-voltage trunk lies on, the generator's included.
    /// </summary>
    [ViewVariables]
    public HashSet<Vector2i> TrunkTiles = new();

    /// <summary>
    ///     The tiles of the strips' low-voltage cable that touch nothing else: no cable of the facility's network may be
    ///         laid on or beside them, or the strip's relay would be fed by another district's power.
    /// </summary>
    [ViewVariables]
    public HashSet<Vector2i> IsolatedLowVoltageTiles = new();

    /// <summary>
    ///     The districts whose bus has been live: a change of theirs from now on is not the raid opening.
    /// </summary>
    [ViewVariables]
    public HashSet<int> LiveBefore = new();

    /// <summary>
    ///     By district, the state the last remote switch put it to, until its bus follows (or its window ends).
    /// </summary>
    [ViewVariables]
    public Dictionary<int, bool> RemoteSwitch = new();

    /// <summary>
    ///     By district, when its <see cref="RemoteSwitch"/> stops counting (the window is
    ///         <see cref="Content.Shared._KS14.Extraction.Themes.Power.KsRaidPowerSettings.RemoteSwitchWindow"/>).
    /// </summary>
    [ViewVariables, AutoPausedField]
    public Dictionary<int, TimeSpan> RemoteSwitchEnd = new();
}

/// <summary>
///     One district's chain: a line of three tiles against a wall in a room of the district, from the substation at
///         <see cref="Tiles"/>[0], by the area power receiver on the wall at [1], to the bus relay at [2].
/// </summary>
public sealed class KsRaidStrip
{
    public int District;

    /// <summary>
    ///     The bus channel the relay feeds (<see cref="KsRaidDistricts.GetChannel"/>).
    /// </summary>
    public int Channel;

    /// <summary>
    ///     Index into the map's rooms of the room the strip stands in.
    /// </summary>
    public int Room;

    public Vector2i[] Tiles = [];

    public Vector2i SubstationTile => Tiles[0];

    public Vector2i ApcTile => Tiles[1];

    public Vector2i RelayTile => Tiles[2];

    /// <summary>
    ///     Where the district's low-voltage network meets the strip's: the core's area power receiver tile (the core's
    ///         network is the plant's), any other strip's <see cref="JoinTile"/>. Null for a strip whose cable stays apart.
    /// </summary>
    public Vector2i? NetworkRoot => District == KsRaidDistricts.Core ? ApcTile : JoinTile;

    /// <summary>
    ///     The wall the area power receiver hangs on.
    /// </summary>
    public Direction WallSide;

    /// <summary>
    ///     The last tile of the trunk before the substation, on bare plating where it can be cut; null where the strip
    ///         has none (the core's, beside the generator, or a strip with no floor to spare beside its substation).
    /// </summary>
    public Vector2i? LeadTile;

    /// <summary>
    ///     Where the district's low-voltage cable meets the strip's, on the tile across from the area power receiver's wall;
    ///         null in a strip whose cable stays apart (the core's, which is the network's head, or any when the plant does
    ///         not join the network).
    /// </summary>
    public Vector2i? JoinTile;

    public EntityUid Substation;
    public EntityUid Apc;
    public EntityUid Relay;
}
