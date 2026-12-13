using Content.Shared._KS14.Extraction.Deployment;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     Added to a raid fixture while someone holds on to it, and gone when the last of them lets go: the shimmer it
///         wears meanwhile (<see cref="KsRaidChargeShimmerSystem"/>). Add it first to name another set.
/// </summary>
[RegisterComponent]
public sealed partial class KsRaidChargeShimmerComponent : Component
{
    [DataField]
    public ProtoId<KsRaidTravelEffectsPrototype> Effects = "KsRaidTravelEffectsDefault";

    /// <summary>
    ///     How many are holding on.
    /// </summary>
    [ViewVariables]
    public int Users;

    [ViewVariables]
    public List<EntityUid> Shimmers = new();
}
