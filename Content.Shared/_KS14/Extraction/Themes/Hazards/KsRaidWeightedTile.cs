using Content.Shared.Maps;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes.Hazards;

/// <summary>
///     A floor tile drawn by weight.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidWeightedTile
{
    [DataField(required: true)]
    public ProtoId<ContentTileDefinition> Tile;

    [DataField]
    public float Weight = 1f;
}
