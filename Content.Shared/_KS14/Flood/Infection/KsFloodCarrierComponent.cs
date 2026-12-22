using Content.Shared.Destructible.Thresholds;

namespace Content.Shared._KS14.Flood.Infection;

/// <summary>
/// A form that ruptures into a swarm of infectors, on attacking, on dying or at will.
/// </summary>
[RegisterComponent]
[Access(typeof(KsSharedFloodCarrierSystem))]
public sealed partial class KsFloodCarrierComponent : Component
{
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

    /// <summary>
    /// How close its target must be for an autonomous carrier to rupture.
    /// </summary>
    [DataField]
    public float AutoRuptureRange = 3f;

    /// <summary>
    /// The NPC blackboard key holding the target an autonomous carrier ruptures next to.
    /// </summary>
    [DataField]
    public string TargetKey = "Target";
}
