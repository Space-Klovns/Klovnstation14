using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._KS14.Flood.Swarm;

/// <summary>
/// An infector that merges with others into one body, which loses members as it is wounded.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(KsSharedFloodSwarmSystem))]
public sealed partial class KsFloodSwarmComponent : Component
{
    /// <summary>
    /// How many infectors it consists of. This is runtime state, saved with the map: setting it in a prototype
    /// changes neither the health nor the sprite, which only follow it as infectors merge and die.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int Members = 1;

    /// <summary>
    /// How many infectors it can grow to.
    /// </summary>
    [DataField]
    public int MaxMembers = 6;

    /// <summary>
    /// When it can next merge.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextMerge;

    /// <summary>
    /// The time between attempts to merge, and before the first.
    /// </summary>
    [DataField]
    public TimeSpan MergeInterval = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How close another swarm must be to merge with it.
    /// </summary>
    [DataField]
    public float MergeRange = 1f;

    /// <summary>
    /// What dead members leave behind.
    /// </summary>
    [DataField]
    public EntProtoId Remains = "KsFloodPuddleIchorSmall";
}
