using Content.Shared.Destructible.Thresholds;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Flood.Carrier;

/// <summary>
/// A form that ruptures into a swarm of infectors, on attacking, on dying or at will.
/// </summary>
[RegisterComponent]
[Access(typeof(KsSharedFloodCarrierSystem))]
public sealed partial class KsFloodCarrierComponent : Component
{
    /// <summary>
    /// What it ruptures into.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId InfectorPrototype;

    /// <summary>
    /// How many infectors it holds. Fewer come out if the hive is at its population cap.
    /// </summary>
    [DataField]
    public MinMax Infectors = new(6, 12);

    /// <summary>
    /// How many tiles the infectors scatter, along each axis.
    /// </summary>
    [DataField]
    public int ScatterRadius = 2;
}
