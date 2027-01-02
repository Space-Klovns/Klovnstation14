using Content.Shared._KS14.Hallucinations.Kinds;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Hallucinations;

/// <summary>
///     One thing a single player can be made to perceive.
/// </summary>
[Prototype]
public sealed partial class KsHallucinationPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public KsHallucinationKind Kind = default!;
}
