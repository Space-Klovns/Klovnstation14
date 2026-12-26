using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Flood.Npc.Coordination;

/// <summary>
/// An autonomous form carrying out an overseer's order. What the order is stays on its blackboard, where HTN reads it.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsFloodCoordinationSystem))]
public sealed partial class KsFloodOrderedComponent : Component
{
    /// <summary>
    /// When the form gives up on the order, done or not.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan ExpiresAt;

    /// <summary>
    /// When the form gives up on an attack order, unless it sees its target again first. Null until it has seen the
    /// target or reached where the target was.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan? LosesTargetAt;

    /// <summary>
    /// When the form leaves the place it was ordered to gather at. Null until it gets there.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan? HoldsUntil;

    /// <summary>
    /// How long the form stays at the place it was ordered to gather at.
    /// </summary>
    [DataField]
    public TimeSpan HoldDuration;

    /// <summary>
    /// How long the form remembers a target that is out of its sight.
    /// </summary>
    [DataField]
    public TimeSpan TargetMemory;
}
