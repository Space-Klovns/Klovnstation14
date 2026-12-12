using Robust.Shared.Prototypes;

namespace Content.Shared.Metabolism;

public sealed partial class MetabolismSolutionEntry
{
    /// <summary>
    /// Which stage's metabolism entries reagents use while in this solution. Null uses the stage this entry is keyed by.
    /// </summary>
    [DataField]
    public ProtoId<MetabolismStagePrototype>? KsEffectsStage;
}
