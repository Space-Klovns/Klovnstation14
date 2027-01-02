using Content.Shared._KS14.NPC;
using Content.Server._KS14.NPC.Meters;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     Tuning for <see cref="NpcSquadTacticsSystem"/>: how a squad hunts a hostile it has lost, and when it regroups.
///         Read from the leader, or from an NPC on its own, so a squad always works to one set of numbers.
/// </summary>
[DataDefinition]
public sealed partial class NpcSquadTacticsSettings
{
    #region Caution

    /// <summary>
    ///     The meter that makes this squad careful, read from whoever it concerns: the leader for squad decisions, each
    ///         member for its own. Null for none, and caution then changes nothing.
    /// </summary>
    [DataField]
    public ProtoId<NpcMeterPrototype>? CautionMeter;

    /// <summary>
    ///     With the leader's caution at least this high, the squad hunts a disturbance - stacks up, goes in, sweeps
    ///         the room - rather than walking up to it.
    /// </summary>
    [DataField]
    public float CautiousHuntThreshold = 30f;

    /// <summary>
    ///     How far a member strays from its leader before regrouping, at full caution. It shrinks from
    ///         <see cref="RegroupDistance"/> towards this as the member's own caution rises.
    /// </summary>
    [DataField]
    public float CautiousRegroupDistance = 3.5f;

    #endregion

    #region Regrouping

    /// <summary>
    ///     A member further than this from its leader, in tiles, with nothing going on, goes back to it. Less, the more
    ///         cautious it is: see <see cref="CautiousRegroupDistance"/>.
    /// </summary>
    [DataField]
    public float RegroupDistance = 8f;

    /// <summary>
    ///     How close to the leader a regrouping member gets.
    /// </summary>
    [DataField]
    public float RegroupRange = 2.5f;

    /// <summary>
    ///     A member that has seen or heard of a hostile within this long has something going on.
    /// </summary>
    [DataField]
    public TimeSpan RegroupQuietTime = TimeSpan.FromSeconds(20);

    /// <summary>
    ///     How recently a member must have seen or heard of a hostile for the squad to leave it be, rather than regroup it
    ///         on its leader once the fight is over. Shorter than <see cref="RegroupQuietTime"/>, which also holds back
    ///         walking home, so a member out of the fight is not left standing for the whole of that.
    /// </summary>
    [DataField]
    public TimeSpan RegroupContactHold = TimeSpan.FromSeconds(20);

    /// <summary>
    ///     Whether a member that is not in a fight others are in, and further than <see cref="RegroupDistance"/> from the
    ///         nearest of those fighting, is ordered to regroup on them. Off, it stays wherever it was until the fight is over
    ///         (unless it takes up a callout itself).
    /// </summary>
    [DataField]
    public bool CloseUpInFight;

    #endregion
}
