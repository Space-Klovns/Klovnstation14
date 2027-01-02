using Content.Shared.Chemistry.Reagent;
using Robust.Shared.Prototypes;

namespace Content.Shared.Chemistry.Reaction;

public sealed partial class ReactionPrototype
{
    /// <summary>
    ///     Reagents that stop this reaction from happening while any amount of them is in the solution. They
    ///         are not consumed.
    /// </summary>
    [DataField]
    public HashSet<ProtoId<ReagentPrototype>> KsInhibitors = [];
}
