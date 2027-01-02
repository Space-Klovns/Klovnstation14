using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Hallucinations;

/// <summary>
///     Marks a map whose players each perceive it differently.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsHallucinationZoneComponent : Component
{
    /// <summary>
    ///     What players on this map hallucinate. Null means nothing. Only the server reads it, so it isn't networked.
    /// </summary>
    [DataField]
    public ProtoId<KsHallucinationProfilePrototype>? Profile;
}
