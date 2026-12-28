namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     The planned way at a hostile nobody can get at: what each step costs, and how long it gets.
/// </summary>
public sealed partial class NpcSquadTacticsSettings
{
    /// <summary>
    ///     Whether the squad makes a plan for a hostile it can see and cannot get at, rather than leaving each member to it.
    ///         See <see cref="Plan.NpcSquadGoap"/>.
    /// </summary>
    [DataField]
    public bool Planning;

    /// <summary>
    ///     How long nobody has to have a shot before it counts as a problem: someone ducking behind a pillar is not one.
    /// </summary>
    [DataField]
    public TimeSpan PlanGrace = TimeSpan.FromSeconds(3);

    /// <summary>
    ///     How long a plan may take before it is given up on.
    /// </summary>
    [DataField]
    public TimeSpan PlanTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    ///     How long after a plan that could not be made or carried out before trying again.
    /// </summary>
    [DataField]
    public TimeSpan PlanCooldown = TimeSpan.FromSeconds(20);

    /// <summary>
    ///     How long after a plan that worked before planning again. Short: it is only there for a shot that comes and goes.
    /// </summary>
    [DataField]
    public TimeSpan PlanSuccessCooldown = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     The most damage something may take to break for it to be worth shooting out. Enough for ordinary windows, at 50, and
    ///         not for reinforced ones, at 75, or grilles, so that nobody can drain a squad's ammo from behind armoured glass.
    /// </summary>
    [DataField]
    public float PlanBreakDamage = 60f;

    /// <summary>
    ///     How long members shoot at something before giving up on it.
    /// </summary>
    [DataField]
    public TimeSpan PlanBreakTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    ///     What going in on a hostile with a gun in its hand costs a plan, on top of going in at all, in about the seconds
    ///         other steps cost. Above what a flashbang costs, a squad with one softens up a room with an armed hostile in
    ///         it first, and does not waste one on anybody else.
    /// </summary>
    [DataField]
    public float PlanRushRisk = 6f;

    /// <summary>
    ///     How long after a flashbang goes in to go in after it, for it to go off first.
    /// </summary>
    [DataField]
    public TimeSpan PlanFlashWait = TimeSpan.FromSeconds(2.5);

    /// <summary>
    ///     How long after smoke goes off to go in after it, for the cloud to fill the room first.
    /// </summary>
    [DataField]
    public TimeSpan PlanSmokeSettle = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     How long members keep their internals on for, from when gas is about to go in, whatever the air: long enough to
    ///         go through the cloud. Breathing it still keeps them on after.
    /// </summary>
    [DataField]
    public TimeSpan PlanSmokeInternalsTime = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     The chance a plan puts smoke in before a grenade, where it could do either, from 0 to 1. Rolled once a plan, and
    ///         holds for it. Flashbangs still come first.
    /// </summary>
    [DataField]
    public float PlanSmokeOverFragChance = 0.5f;

    /// <summary>
    ///     How long members have to get out of sight when they have to, before the plan ends.
    /// </summary>
    [DataField]
    public TimeSpan PlanCoverTime = TimeSpan.FromSeconds(8);

    /// <summary>
    ///     How hurt a squad in a fight has to be, as the health left among its members from 0 to 1, for it to break contact and
    ///         patch itself up. 0 to fight to the end.
    /// </summary>
    [DataField]
    public float PlanWithdrawHealth;

    /// <summary>
    ///     The nearest a grenade may land to any member for it to be thrown at all.
    /// </summary>
    [DataField]
    public float PlanFragClearance = 4f;

    /// <summary>
    ///     What waiting at the exits costs a plan with a way in standing open, in about the seconds other steps cost. Under the
    ///         risk of walking in on a gun, and over softening the room up first, so that only a squad that cannot soften it
    ///         up waits. With every way shut it costs <see cref="PlanHoldShutCost"/> on top, which keeps that true of forcing
    ///         the door as well.
    /// </summary>
    [DataField]
    public float PlanHoldCost = 6f;

    /// <summary>
    ///     What waiting at the exits costs on top of <see cref="PlanHoldCost"/> with no way in open.
    /// </summary>
    [DataField]
    public float PlanHoldShutCost = 7f;

    /// <summary>
    ///     How long to wait at the exits for the hostile to come out, before going in after it.
    /// </summary>
    [DataField]
    public TimeSpan PlanHoldTime = TimeSpan.FromSeconds(12);

    /// <summary>
    ///     How hurt a member has to be, as the health it has left from 0 to 1, to use its meds before going in on a gun.
    /// </summary>
    [DataField]
    public float PlanPatchHealth = 0.7f;

    /// <summary>
    ///     How long members have to use their meds before the squad goes in without them.
    /// </summary>
    [DataField]
    public TimeSpan PlanPatchTime = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     How empty a magazine has to be, as the share of it left from 0 to 1, to change it before going in.
    /// </summary>
    [DataField]
    public float PlanReloadFraction = 0.5f;

    /// <summary>
    ///     How long members have to change magazines before the squad goes in without.
    /// </summary>
    [DataField]
    public TimeSpan PlanTopUpTime = TimeSpan.FromSeconds(4);

    /// <summary>
    ///     How fast a member walks, in tiles a second, to turn a walk into a plan cost.
    /// </summary>
    [DataField]
    public float PlanWalkSpeed = 4.5f;

    /// <summary>
    ///     What forcing a door costs a plan, in about the seconds other steps cost.
    /// </summary>
    [DataField]
    public float PlanForceDoorCost = 6f;

    /// <summary>
    ///     What going into the room costs a plan, before the risk of walking in on a gun.
    /// </summary>
    [DataField]
    public float PlanEnterCost = 2f;

    /// <summary>
    ///     What breaking glass costs a plan before the time it takes to get through it, which <see cref="PlanBreakGlassDamagePerSecond"/> turns into seconds.
    /// </summary>
    [DataField]
    public float PlanBreakGlassCost = 4f;

    /// <summary>
    ///     How much damage a second the squad deals to glass, to turn the damage it has to take into a plan cost.
    /// </summary>
    [DataField]
    public float PlanBreakGlassDamagePerSecond = 10f;

    /// <summary>
    ///     What throwing a flashbang costs a plan.
    /// </summary>
    [DataField]
    public float PlanFlashbangCost = 2f;

    /// <summary>
    ///     What throwing a grenade into the room costs a plan.
    /// </summary>
    [DataField]
    public float PlanFragCost = 3f;

    /// <summary>
    ///     What getting out of sight costs a plan.
    /// </summary>
    [DataField]
    public float PlanTakeCoverCost = 4f;

    /// <summary>
    ///     What patching up a wounded member costs a plan.
    /// </summary>
    [DataField]
    public float PlanPatchUpCost = 3f;

    /// <summary>
    ///     What reloading or topping up ammunition costs a plan.
    /// </summary>
    [DataField]
    public float PlanTopUpCost = 1.5f;

    /// <summary>
    ///     What smoke costs a plan, with the settle on top: over a grenade and under waiting at an open way, so a squad that can
    ///         soften a room with it does, and uses a flashbang first. Whether a grenade also comes first is down to chance: see
    ///         <see cref="PlanSmokeOverFragChance"/>.
    /// </summary>
    [DataField]
    public float PlanSmokeCost = 2.5f;

    /// <summary>
    ///     How long something to throw has to leave a hand, once ordered, before something is taken to be wrong.
    /// </summary>
    [DataField]
    public TimeSpan ThrowTimeout = TimeSpan.FromSeconds(4);

    /// <summary>
    ///     The longest to wait on a grenade that was thrown, should it never go off.
    /// </summary>
    [DataField]
    public TimeSpan FragWaitLimit = TimeSpan.FromSeconds(8);

    /// <summary>
    ///     How often a plan under way is looked over again, to see whether the facts it was made on have changed.
    /// </summary>
    [DataField]
    public TimeSpan PlanReviewInterval = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     How far off the spot it was sent to a member getting out of sight may stop.
    /// </summary>
    [DataField]
    public float CoverOrderRange = 12f;

    /// <summary>
    ///     How long the rest get to clear before a wired charge is set off regardless.
    /// </summary>
    [DataField]
    public TimeSpan ClearingTime = TimeSpan.FromSeconds(3);
}
