using Content.Shared.Decals;
using Content.Shared.Maps;
using Content.Shared.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Procedural;

/// <summary>
///     Re-dresses the corridors of some regions: a walkway down the middle of each 3-wide stretch, side floor either
///         side of it, and hazard stripes on the side tiles along the edges they share with the walkway. Corridors of
///         any other width get the side floor only (<see cref="KsCorridorDressingPlanner"/>). Works on the floor the
///         corridor layers laid, whatever their tile and width (<c>KsCorridorNetworkDunGen.RegionLooks</c>), so it
///         restates neither. List it last, after the skirting, whose decals it takes off the tiles it dresses.
/// </summary>
public sealed partial class KsCorridorDressingDunGen : IDunGenLayer
{
    /// <summary>
    ///     The regions whose corridors are dressed. A corridor tile's region is <see cref="KsDungeonRegion.Core"/> for
    ///         the core's corridors; on a map with a belt the area it stands in (<see cref="KsDungeonRegion.Belt"/> or
    ///         <see cref="KsDungeonRegion.Outer"/> for a sector's); otherwise <see cref="KsDungeonRegion.Outer"/>.
    /// </summary>
    [DataField]
    public List<KsDungeonRegion> Regions = new() { KsDungeonRegion.Outer };

    /// <summary>
    ///     Floor either side of the walkway, and of every corridor too narrow or too wide for one.
    /// </summary>
    [DataField(required: true)]
    public ProtoId<ContentTileDefinition> SideTile;

    /// <summary>
    ///     Floor under the walkway.
    /// </summary>
    [DataField(required: true)]
    public ProtoId<ContentTileDefinition> WalkwayTile;

    /// <summary>
    ///     Spawned on every walkway tile without a door. Null: bare floor.
    /// </summary>
    [DataField]
    public EntProtoId? Walkway;

    /// <summary>
    ///     The fewest tiles a connected piece of walkway may have; a shorter piece (a lone tile in a widening) is side
    ///         floor instead.
    /// </summary>
    [DataField]
    public int MinWalkwayLength = 3;

    /// <summary>
    ///     A stripe along one edge of a side tile, keyed by that edge: North, East, South, West. Name the decal by
    ///         the edge its sprite covers, not by its id (upstream's <c>WarnLineW</c> covers the north edge).
    /// </summary>
    [DataField]
    public Dictionary<Direction, ProtoId<DecalPrototype>> LineDecals = new();

    /// <summary>
    ///     A stripe over two neighbouring edges, keyed by the diagonal between them.
    /// </summary>
    [DataField]
    public Dictionary<Direction, ProtoId<DecalPrototype>> CornerDecals = new();

    /// <summary>
    ///     A stripe over three edges, keyed by the middle one (the edge opposite it is open).
    /// </summary>
    [DataField]
    public Dictionary<Direction, ProtoId<DecalPrototype>> EndDecals = new();

    /// <summary>
    ///     The small square in one corner of a side tile that touches the walkway only diagonally, keyed by that
    ///         corner.
    /// </summary>
    [DataField]
    public Dictionary<Direction, ProtoId<DecalPrototype>> InnerCornerDecals = new();

    [DataField]
    public Color? DecalColor;

    /// <summary>
    ///     Take the decals earlier layers left on the dressed tiles (the skirting's) off first.
    /// </summary>
    [DataField]
    public bool ClearDecals = true;

    /// <summary>
    ///     The decal for one planned stripe, if the layer has one for its shape and direction.
    /// </summary>
    public ProtoId<DecalPrototype>? DecalFor(KsCorridorDecal decal)
    {
        var table = decal.Shape switch
        {
            KsDressingDecalShape.Line => LineDecals,
            KsDressingDecalShape.Corner => CornerDecals,
            KsDressingDecalShape.End => EndDecals,
            _ => InnerCornerDecals,
        };

        if (table.TryGetValue(decal.Direction, out var id))
            return id;

        return null;
    }
}
