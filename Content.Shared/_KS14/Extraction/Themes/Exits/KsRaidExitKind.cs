using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes.Exits;

/// <summary>
///     One conditional extraction point a <see cref="KsRaidExitMix"/> can draw, and how often against the others. What
///         the kind needs (cargo for a crate pad, power for a pod bay) is on its own prototype, not here.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidExitKind
{
    [DataField(required: true)]
    public EntProtoId Prototype;

    [DataField]
    public float Weight = 1f;
}
