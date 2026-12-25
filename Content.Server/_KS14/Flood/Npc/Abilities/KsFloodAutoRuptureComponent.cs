namespace Content.Server._KS14.Flood.Npc.Abilities;

/// <summary>
/// A carrier that ruptures by itself next to its target while no player controls it.
/// </summary>
[RegisterComponent]
[Access(typeof(KsFloodAutoRuptureSystem))]
public sealed partial class KsFloodAutoRuptureComponent : Component
{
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
