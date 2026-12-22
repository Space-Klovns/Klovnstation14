using Content.Shared.Actions;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Grows a structure on the performer's tile, or on the tile an overseer is viewing.
/// </summary>
public sealed partial class KsFloodBuildActionEvent : InstantActionEvent
{
    /// <summary>
    /// The structure to grow.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId<KsFloodBiomassComponent> Prototype;

    /// <summary>
    /// Whether to lay carpet on the four neighbouring tiles too.
    /// </summary>
    [DataField]
    public bool CarpetAround;
}
