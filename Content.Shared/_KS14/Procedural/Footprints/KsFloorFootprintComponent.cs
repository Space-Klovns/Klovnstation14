using Content.Shared.Decals;
using Content.Shared.Maps;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Procedural.Footprints;

/// <summary>
///     What comes with a placed thing: the floor tile and the decals under it. Data only, read by generators for the
///         things they placed (Content.Server's <c>KsRaidFootprintSystem</c> for a raid map), never at MapInit: a tile
///         change there would break mapped maps and the save test. Nothing is added to a prototype without it.
/// </summary>
[RegisterComponent]
public sealed partial class KsFloorFootprintComponent : Component
{
    /// <summary>
    ///     The floor tile laid under the thing. Null: the tile stays as it is.
    /// </summary>
    [DataField]
    public ProtoId<ContentTileDefinition>? Tile;

    /// <summary>
    ///     The decals put on the tile, at its corner as the skirting does.
    /// </summary>
    [DataField]
    public List<ProtoId<DecalPrototype>> Decals = new();

    /// <summary>
    ///     The colour of every decal. Null: the decal's own.
    /// </summary>
    [DataField]
    public Color? DecalColor;

    /// <summary>
    ///     Whether the decals already on the tile (a corridor's skirting, its walkway stripes) are removed first, when
    ///         the footprint lays a <see cref="Tile"/> or puts decals of its own.
    /// </summary>
    [DataField]
    public bool ClearDecals = true;

    /// <summary>
    ///     Whether a catwalk on the tile (a corridor's walkway) is removed when the footprint lays a <see cref="Tile"/>:
    ///         the walkway runs up to the thing and on past it, not under it.
    /// </summary>
    [DataField]
    public bool ClearCatwalk = true;
}
