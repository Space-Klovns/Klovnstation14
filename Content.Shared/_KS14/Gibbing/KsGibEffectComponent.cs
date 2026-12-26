using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Gibbing;

/// <summary>
///     Spawns a visual effect where this entity is gibbed. Entities without this component play none,
///         as the sprite of an effect only suits bodies of a matching shape.
/// </summary>
[RegisterComponent]
public sealed partial class KsGibEffectComponent : Component
{
    /// <summary>
    /// The effect spawned at the place of the gibbed entity.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Effect;
}
