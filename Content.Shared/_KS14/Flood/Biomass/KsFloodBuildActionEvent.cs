using Robust.Shared.Audio;
using Content.Shared.Actions;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Grows a structure where the performer clicks, within reach of its body or of the view an overseer is using.
/// </summary>
public sealed partial class KsFloodBuildActionEvent : WorldTargetActionEvent
{
    /// <summary>
    /// The structure to grow.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId<KsFloodBiomassComponent> Prototype;

    /// <summary>
    /// The infestation stage the hive must have reached.
    /// </summary>
    [DataField]
    public int MinimumStage;

    /// <summary>
    /// Whether to lay carpet on the four tiles next to the structure too.
    /// </summary>
    [DataField]
    public bool CarpetAround;

    /// <summary>
    /// Heard where the structure grows.
    /// </summary>
    [DataField]
    public SoundSpecifier Sound = KsFloodSounds.Collection("KsFloodBuild");
}
