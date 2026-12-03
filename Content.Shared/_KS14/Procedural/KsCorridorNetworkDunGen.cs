using Content.Shared.Maps;
using Content.Shared.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Procedural;

/// <summary>
///     Replaces <c>CorridorDunGen</c> for rooms with several doors: adds extra entrances, joins the rooms (not their
///         doors) with a spanning tree of corridors, gives every door the tree missed a corridor of its own or removes
///         it, then adds loops where they save a long walk. Rooms already joined by <see cref="KsRoomLinkDunGen"/>
///         count as joined. With a structural core, corridors stay on their own side of its edge: the core's join
///         only core doors, the rest only outer ones, and a connector room is the only thing joining the two.
/// </summary>
public sealed partial class KsCorridorNetworkDunGen : IDunGenLayer
{
    /// <summary>
    ///     How far one corridor is searched for before giving up on it; as <c>CorridorDunGen</c>.
    /// </summary>
    [DataField]
    public int PathLimit = 2048;

    /// <summary>
    ///     How wide to make the corridors; as <c>CorridorDunGen</c>.
    /// </summary>
    [DataField]
    public float Width = 3f;

    [DataField(required: true)]
    public ProtoId<ContentTileDefinition> Tile;

    /// <summary>
    ///     Floor of the corridors inside a structural core (<see cref="KsCoreDunGen"/>). Null: <see cref="Tile"/>.
    /// </summary>
    [DataField]
    public ProtoId<ContentTileDefinition>? CoreTile;

    /// <summary>
    ///     Width of the corridors inside a structural core. Null: <see cref="Width"/>.
    /// </summary>
    [DataField]
    public float? CoreWidth;

    /// <summary>
    ///     Chance per side without a door to add one at its middle, up to <see cref="MaxEntrancesPerRoom"/>.
    /// </summary>
    [DataField]
    public float ExtraEntranceChance;

    /// <summary>
    ///     Extra entrances stop once a room has this many doors of any kind.
    /// </summary>
    [DataField]
    public int MaxEntrancesPerRoom = 1;

    /// <summary>
    ///     Extra corridors after the spanning tree, as a fraction of its edge count, rounded half up.
    /// </summary>
    [DataField]
    public float LoopFraction;

    /// <summary>
    ///     A loop is only built if the walk it replaces is at least this many times its straight (Manhattan) length.
    /// </summary>
    [DataField]
    public float LoopMinDetour = 2f;

    /// <summary>
    ///     Loops and the corridors for doors the tree missed are only tried between doors at most this far apart, in
    ///         tiles.
    /// </summary>
    [DataField]
    public float LoopMaxLength = 40f;
}
