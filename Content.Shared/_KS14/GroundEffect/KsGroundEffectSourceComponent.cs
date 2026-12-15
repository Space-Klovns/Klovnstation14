using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.GroundEffect;

/// <summary>
///     Makes an anchored entity throw up its own <see cref="KsGroundEffectPrototype"/> under whatever crosses its tile,
///         in place of the tile's and of any puddle's: knee-deep water (<c>FloorWaterEntity</c>) is an entity over the
///         tile, not a tile of its own. Data only, read by the client when a contact point enters the tile.
/// </summary>
[RegisterComponent]
public sealed partial class KsGroundEffectSourceComponent : Component
{
    [DataField(required: true)]
    public ProtoId<KsGroundEffectPrototype> Effect;
}
