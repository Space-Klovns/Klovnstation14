using Content.Shared.Maps;
using Content.Shared.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Procedural;

/// <summary>
///     Joins rooms that face each other across a small gap with a straight one-tile passage and a door at each end; a
///         shared wall (gap 1) gets a single door. Runs after <c>PrefabDunGen</c> and must be followed by a corridor
///         layer, which builds the walls along the passages.
/// </summary>
/// <remarks>
///     A room is walked out from the middle of each of its four sides; the first room met within <see cref="MaxGap"/>
///         empty tiles is the partner. At most one link per pair of rooms. Every door it makes is added to the rooms'
///         entrances and to <see cref="Dungeon.KsDoorTiles"/>, and every link to <see cref="Dungeon.KsConnections"/>.
/// </remarks>
public sealed partial class KsRoomLinkDunGen : IDunGenLayer
{
    /// <summary>
    ///     Floor for the passage tiles between the two doors; the doors get theirs from the entrance layer.
    /// </summary>
    [DataField(required: true)]
    public ProtoId<ContentTileDefinition> Tile;

    /// <summary>
    ///     Floor for passages between rooms of a structural core (<see cref="KsCoreDunGen"/>), which count as the core's
    ///         corridors. Null: <see cref="Tile"/>.
    /// </summary>
    [DataField]
    public ProtoId<ContentTileDefinition>? CoreTile;

    /// <summary>
    ///     Largest number of empty tiles between two facing room edges that still links them.
    /// </summary>
    [DataField]
    public int MaxGap = 3;

    /// <summary>
    ///     Chance each valid candidate is taken, drawn for every candidate in order.
    /// </summary>
    [DataField]
    public float LinkChance = 1f;

    /// <summary>
    ///     A room never gets more doors than this from this layer, counting the doors it already has.
    /// </summary>
    [DataField]
    public int MaxEntrancesPerRoom = 4;
}
