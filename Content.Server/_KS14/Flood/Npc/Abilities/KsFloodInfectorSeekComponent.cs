using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Flood.Npc.Abilities;

/// <summary>
/// An infector that uses whatever is in reach by itself while no player controls it.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsFloodInfectorSeekSystem))]
public sealed partial class KsFloodInfectorSeekComponent : Component
{
    /// <summary>
    /// The time between looks around.
    /// </summary>
    [DataField]
    public TimeSpan Interval = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// When it next looks around.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextSeek;

    /// <summary>
    /// How close a corpse must be to latch onto it without having been assigned it.
    /// </summary>
    [DataField]
    public float CorpseSearchRange = 1.4f;

    /// <summary>
    /// The NPC blackboard key for how close a living enemy must be to come before a corpse.
    /// </summary>
    [DataField]
    public string EnemyReachKey = "FloodEnemyReach";
}
