using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Squad.Tactics.Hunt;

/// <summary>
///     The latest disturbance a squad (or an NPC on its own) has heard of and not yet dealt with: somewhere something
///         happened, with nobody seen. A cautious squad hunts it rather than walking up to it. See
///         <see cref="NpcSquadTacticsSystem.NoteDisturbance"/>.
/// </summary>
[RegisterComponent]
[Access(typeof(NpcHuntSystem), typeof(NpcSquadTacticsSystem))]
public sealed partial class NpcPendingDisturbanceComponent : Component
{
    /// <summary>
    ///     Where it happened, relative to the grid or map.
    /// </summary>
    [ViewVariables]
    public EntityCoordinates Coordinates;

    [ViewVariables]
    public TimeSpan ReportedAt;

    /// <summary>
    ///     Whether it has been looked at to see if anyone can get there. It costs a walk over the floor, so only the once.
    /// </summary>
    public bool CheckedReachable;
}
