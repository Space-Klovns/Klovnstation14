using Content.Server._KS14.NPC.Systems;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Hearing;

/// <summary>
///     A squad, or an NPC on its own, answering a fight it heard (<see cref="NpcHearingComponent.MaxRespondingSquads"/>).
///         On the squad's entity, or on the NPC. Nothing ticks it: one past <see cref="ExpiresAt"/> is skipped when read
///         and removed the next time a disturbance comes across it.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(NpcSensorSystem))]
public sealed partial class NpcDisturbanceClaimComponent : Component
{
    /// <summary>
    ///     Where the fight is, relative to the grid or map: the last disturbance it heard there.
    /// </summary>
    [ViewVariables]
    public EntityCoordinates Coordinates;

    [AutoPausedField, ViewVariables]
    public TimeSpan ExpiresAt;

    /// <summary>
    ///     The member that heard it, whose factions decide who it counts against.
    /// </summary>
    [ViewVariables]
    public EntityUid ClaimantUid;
}
