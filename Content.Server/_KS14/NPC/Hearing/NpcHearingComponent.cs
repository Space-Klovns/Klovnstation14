using Content.Server._KS14.NPC.Systems;

namespace Content.Server._KS14.NPC.Hearing;

/// <summary>
///     How an NPC with <see cref="Components.NpcSensorsComponent"/> hears a disturbance (a gunshot): how far, through
///         what, and whether it still comes when enough others already answer the same fight. Opt-in: one without it
///         hears everything within a sound's range, through walls, as ever. Read by <see cref="NpcSensorSystem"/>; the
///         leash on hearing is <c>NpcHomeComponent.HearingLeash</c>.
/// </summary>
[RegisterComponent]
[Access(typeof(NpcSensorSystem))]
public sealed partial class NpcHearingComponent : Component
{
    /// <summary>
    ///     Its share, 0 to 1, of a sound's range. Never more than the sound's whole range: no NPC hears further than one
    ///         without this.
    /// </summary>
    [DataField]
    public float RangeFactor = 1f;

    /// <summary>
    ///     A further share, 0 to 1, of that reach when no line of sight runs from the sound to it: a wall, a shut door.
    ///         1: walls change nothing.
    /// </summary>
    [DataField]
    public float OccludedRangeFactor = 1f;

    /// <summary>
    ///     How many squads, an NPC on its own counting as one, may answer one fight. Once this many groups not hostile to
    ///         it already answer a fight within <see cref="ClaimRadius"/>, it does not hear it. Its own squad never counts,
    ///         so a squad answering a fight hears it whole, and nor do those already fighting. 0: no limit.
    /// </summary>
    [DataField]
    public int MaxRespondingSquads;

    /// <summary>
    ///     Tiles: how near a fight already answered another disturbance has to be to count as the same fight.
    /// </summary>
    [DataField]
    public float ClaimRadius = 10f;

    /// <summary>
    ///     How long an answer counts after the last shot it heard there.
    /// </summary>
    [DataField]
    public TimeSpan ClaimTime = TimeSpan.FromSeconds(30);
}
