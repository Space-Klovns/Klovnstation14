using Content.Shared.EntityTable;
using Content.Shared.Maps;
using Content.Shared.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Procedural;

/// <summary>
///     Gives a dungeon's structural core its own look: walls of its own around the core and connector rooms and along
///         the core's corridors, and lights along those corridors. Runs after the corridor and entrance layers and
///         before <c>WallMountDunGen</c> and <c>BoundaryWallDunGen</c>, which then leave the core's walls alone.
///         Nothing happens without a core.
/// </summary>
public sealed partial class KsCoreDressingDunGen : IDunGenLayer
{
    [DataField(required: true)]
    public EntProtoId Wall;

    /// <summary>
    ///     For a wall with no floor beside it on any side. Defaults to <see cref="Wall"/>.
    /// </summary>
    [DataField]
    public EntProtoId? CornerWall;

    /// <summary>
    ///     For the walls of connector rooms. Defaults to <see cref="Wall"/>.
    /// </summary>
    [DataField]
    public EntProtoId? ConnectorWall;

    /// <summary>
    ///     Floor under the walls.
    /// </summary>
    [DataField(required: true)]
    public ProtoId<ContentTileDefinition> Tile;

    /// <summary>
    ///     What is mounted along the core's corridors, on a floor tile beside a wall and facing away from it.
    /// </summary>
    [DataField]
    public ProtoId<EntityTablePrototype>? Lights;

    /// <summary>
    ///     Least distance, in tiles, between two lights.
    /// </summary>
    [DataField]
    public int LightSpacing = 6;
}
