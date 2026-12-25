namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     Breaching charges: where one goes, what makes one spot better than another, and keeping clear of the blast.
/// </summary>
public sealed partial class NpcSquadTacticsSettings
{
    /// <summary>
    ///     How close to a charge going off the hostile has to be to count as softened up by it.
    /// </summary>
    [DataField]
    public float PlanChargeBlastRange = 3f;

    /// <summary>
    ///     Whether a hunt shut out of a room blows its way in, rather than holding outside it. A plan only has charges for a hostile
    ///         in sight; this is for going through a wall after a noise, so it should be for those meant to be frightening.
    /// </summary>
    [DataField]
    public bool HuntCharges;

    /// <summary>
    ///     The least pressure either side of a charge can have, in kPa: nobody blows a hole through to a room with nothing in it.
    /// </summary>
    [DataField]
    public float PlanChargeMinPressure = 50f;

    /// <summary>
    ///     Whether a plan with no room to go by, or none of whose walls will do, blows what stands between the squad and the
    ///         hostile it can see: the glass itself, if a charge goes on it, or a wall beside it. A hostile behind a window
    ///         somewhere too big or too open to be taken for a room used to be left alone, whoever had a charge.
    /// </summary>
    [DataField]
    public bool PlanChargeBarrier = true;

    /// <summary>
    ///     Whether a wall to blow is chosen by how good a way in it makes (<c>NpcSquadTacticsSystem.BreachScore.cs</c>) rather
    ///         than by which is the shortest walk: the hole nearest where the hostile is believed to be, not beside a way in
    ///         there already is or a hole blown lately, with the spot the charge is set off from out of the hostiles' sight.
    ///         For squads that are there to breach; everyone else walks to the nearest wall.
    /// </summary>
    [DataField]
    public bool BreachScoring;

    /// <summary>
    ///     What each tile between the far side of a wall and where the hostile is believed to be costs a wall, with
    ///         <see cref="BreachScoring"/>.
    /// </summary>
    [DataField]
    public float BreachTargetWeight = 1f;

    /// <summary>
    ///     What each step of the walk to a wall costs it, with <see cref="BreachScoring"/>.
    /// </summary>
    [DataField]
    public float BreachWalkWeight = 0.2f;

    /// <summary>
    ///     What a wall within <see cref="BreachOpeningRange"/> tiles of a way in there already is costs, with
    ///         <see cref="BreachScoring"/>: whoever is inside is watching that one.
    /// </summary>
    [DataField]
    public float BreachOpeningPenalty = 10f;

    /// <summary>
    ///     What a wall within <see cref="BreachOpeningRange"/> tiles of where a charge went off in the last
    ///         <see cref="BreachMemoryTime"/> costs, with <see cref="BreachScoring"/> (<see cref="NpcBreachMemoryComponent"/>).
    /// </summary>
    [DataField]
    public float BreachRecentPenalty = 10f;

    /// <summary>
    ///     What a wall costs whose spot to set the charge off from a hostile can see, as far as the squad knows where they
    ///         are, with <see cref="BreachScoring"/>.
    /// </summary>
    [DataField]
    public float BreachSightPenalty = 8f;

    [DataField]
    public float BreachOpeningRange = 3f;

    [DataField]
    public TimeSpan BreachMemoryTime = TimeSpan.FromSeconds(90);

    /// <summary>
    ///     How long a planter may go without getting any nearer its site, by the way it has to walk, before it is given up on.
    ///         Time busy with its hands (a door on the way, sticking the charge on) does not count, and nor does how long the way
    ///         is: nearer each time is bound to get there.
    /// </summary>
    [DataField]
    public TimeSpan PlanChargeTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    ///     What blowing a door costs a plan, before the wait for the charge (<see cref="PlanChargeFuseCost"/>).
    /// </summary>
    [DataField]
    public float PlanBlowDoorCost = 8f;

    /// <summary>
    ///     What blowing a wall costs a plan, before the wait for the charge. It is also what a detour is measured against: see <see cref="MaxDetour"/>.
    /// </summary>
    [DataField]
    public float PlanBlowWallCost = 14f;

    /// <summary>
    ///     How much waiting out a charge's timer costs a plan, per second of it. Less than a second per second: nobody is exposed.
    /// </summary>
    [DataField]
    public float PlanChargeFuseCost = 0.5f;

    /// <summary>
    ///     How long past when it should have gone off before a charge is given up on.
    /// </summary>
    [DataField]
    public TimeSpan ChargeOverdue = TimeSpan.FromSeconds(3);

    /// <summary>
    ///     How long after a charge goes off to look at what it did.
    /// </summary>
    [DataField]
    public TimeSpan BlastTime = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     Anyone nearer a charge than this, in tiles, gets out of sight of it.
    /// </summary>
    [DataField]
    public float ChargeDangerRange = 7f;

    /// <summary>
    ///     How long after finding nobody who could put a charge on a locker to look again.
    /// </summary>
    [DataField]
    public TimeSpan LockerChargeRetry = TimeSpan.FromSeconds(2);
}
