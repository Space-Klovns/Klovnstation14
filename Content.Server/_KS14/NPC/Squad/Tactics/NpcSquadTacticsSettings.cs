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
    #region Hunting

    /// <summary>
    ///     A hostile lost longer ago than this does not start a hunt. Long enough for a squad kept busy after the loss -
    ///         suppressing, pushing, a grenade - to still go after it when that is over.
    /// </summary>
    [DataField]
    public TimeSpan HuntStartAge = TimeSpan.FromSeconds(15);

    /// <summary>
    ///     How long members wait for a hostile they have just lost to show itself again, before going in after it. From when
    ///         it was lost (<see cref="NpcHunt.LostAt"/>), not when the hunt began.
    /// </summary>
    [DataField]
    public TimeSpan WatchTime = TimeSpan.FromSeconds(4);

    /// <summary>
    ///     How long the whole hunt may take before the hostile is given up on. A blast is not cut short by it, and one that
    ///         gets them through starts it over.
    /// </summary>
    [DataField]
    public TimeSpan HuntTimeout = TimeSpan.FromSeconds(25);

    /// <summary>
    ///     How long members wait for each other outside the room before going in regardless.
    /// </summary>
    [DataField]
    public TimeSpan StageTimeout = TimeSpan.FromSeconds(6);

    /// <summary>
    ///     How long members have to get into the room once they go in, before searching wherever they got to. A member
    ///         part way through forcing a door holds this off.
    /// </summary>
    [DataField]
    public TimeSpan EntryTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     How long the squad waits for its doors to be forced before going in anyway, through whichever are open. A door
    ///         part way through being forced holds this off, however long the tool takes.
    /// </summary>
    [DataField]
    public TimeSpan BreachTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     How long members hold the area once the search comes up empty, before standing down.
    /// </summary>
    [DataField]
    public TimeSpan HoldAreaTime = TimeSpan.FromSeconds(8);

    /// <summary>
    ///     Whether members stack up outside the room and go in together, across different ways in where there are
    ///         several. Only ever done with at least two members.
    /// </summary>
    [DataField]
    public bool CanStackUp = true;

    /// <summary>
    ///     How far outside a way in, in tiles, members wait before going in.
    /// </summary>
    [DataField]
    public float StageDistance = 1.5f;

    /// <summary>
    ///     How close to its waiting spot a member has to be to count as in position.
    /// </summary>
    [DataField]
    public float StageArriveRange = 1f;

    /// <summary>
    ///     A way in further than this from a member, in tiles walked round the room, is not one it is sent to.
    /// </summary>
    [DataField]
    public int MaxStageDistance = 16;

    /// <summary>
    ///     How much members prefer ways in near where the hostile, or the disturbance, should be: each tile further from
    ///         it a way in is counts as this many more tiles of walking to get there. Members still spread out across
    ///         every way in before any gets a second; this decides who goes where, and which ways in get someone when
    ///         there are more of them than members. 0: the shortest walk wins outright.
    /// </summary>
    [DataField]
    public float EntranceTargetPreference = 2f;

    /// <summary>
    ///     How far round members will go to get at a hostile instead of breaking in, in tiles walked past the straight line to
    ///         it. With the nearest way in one to force or blow, a way in more than this further is not used; with it opened by
    ///         hand, the rest are a flank, and all are used. A path to the hostile this much longer than the straight line is
    ///         no free way to leave members to walk, and a squad plan weighs a detour this long the same as blowing a wall, so a
    ///         longer one loses to a charge. Above 0.
    /// </summary>
    [DataField]
    public float MaxDetour = 15f;

    /// <summary>
    ///     How far into the room, past the way in, members go when they go in.
    /// </summary>
    [DataField]
    public float EntryDepth = 1.5f;

    /// <summary>
    ///     With no room to search, lockers within this many tiles of where the hostile was lost are searched.
    /// </summary>
    [DataField]
    public float SearchRadius = 6f;

    /// <summary>
    ///     The most lockers and spots checked on their own. Sweeping the room's floor is not counted.
    /// </summary>
    [DataField]
    public int MaxSearchPoints = 10;

    /// <summary>
    ///     Whether a search empties each disposal unit by the room whose light shows something is in it. A unit's light
    ///         only shows with power.
    /// </summary>
    [DataField]
    public bool SearchOccupiedDisposals = true;

    /// <summary>
    ///     Whether a search empties each disposal unit by the room with no power, which shows nothing of what is in it.
    /// </summary>
    [DataField]
    public bool SearchUnpoweredDisposals = true;

    /// <summary>
    ///     Whether a search shoots open a locker somebody saw the hostile get into, or believes it is in, when no member can
    ///         open it: locked, or welded shut. Only those with a gun and a round in it, from where they have a clear shot at
    ///         it. Off, a member is sent to open it all the same, and gives up on it.
    /// </summary>
    [DataField]
    public bool SearchBreakLockers;

    /// <summary>
    ///     How near a locker, in tiles, a member gets to shoot it open (<see cref="SearchBreakLockers"/>).
    /// </summary>
    [DataField]
    public float SearchBreakLockerRange = 3f;

    /// <summary>
    ///     How many rounds NPCs may put into a locker to break it (<see cref="SearchBreakLockers"/>), all of them together,
    ///         before it is given up on: about twice what a security locker takes. Something that has had that many and still
    ///         stands is not worth a magazine more.
    /// </summary>
    [DataField]
    public int SearchBreakLockerRounds = 60;

    /// <summary>
    ///     The most damage a locker may take to break for it to be worth shooting open, as
    ///         <see cref="PlanBreakDamage"/> is for glass. A security locker breaks at 150, which is some 30 rifle rounds at
    ///         point blank through its armour; an ordinary one at 100.
    /// </summary>
    [DataField]
    public float SearchBreakLockerDamage = 200f;

    /// <summary>
    ///     Whether a member that carries a breaching charge that sticks to a locker puts it on one it is believed in, rather than
    ///         shooting it open, when nobody can open it. Tried the once per locker, and shot open if it does not work. Not in a
    ///         squad plan's own hunt, which has charge steps of its own. Off, lockers are only shot open.
    /// </summary>
    [DataField]
    public bool SearchChargeLockers;

    /// <summary>
    ///     How thorough the search is: the share of the room's floor, from 0 to 1, that has to have been seen before
    ///         the room counts as searched. At 1, every tile - round every corner, down every leg of an L - is looked
    ///         at. Lower lets a squad give up once it has seen most of a room.
    /// </summary>
    [DataField]
    public float SearchCoverage = 1f;

    /// <summary>
    ///     A spot, or a tile of floor, is searched once any member has seen it from within this many tiles.
    /// </summary>
    [DataField]
    public float ClearRange = 7f;

    /// <summary>
    ///     A member that has not cleared its spot, or seen the tile it was sweeping towards, within this long - it
    ///         cannot get there, say - gives up on it.
    /// </summary>
    [DataField]
    public TimeSpan SearchPointTimeout = TimeSpan.FromSeconds(12);

    /// <summary>
    ///     How much members sweeping a room keep in sight of each other: a stretch of floor no squadmate can see, from
    ///         within <see cref="SearchCohesionRange"/>, counts as this many tiles further to walk to. 0: each goes for
    ///         whatever unseen floor is nearest, and in a big room they soon lose sight of each other. Around the size of
    ///         the room: they clear it in sight of each other, splitting up only for what nobody can see otherwise.
    /// </summary>
    [DataField]
    public float SearchCohesion;

    /// <summary>
    ///     How far, in tiles, a squadmate can be and still count as keeping a member in sight while sweeping. See
    ///         <see cref="SearchCohesion"/>.
    /// </summary>
    [DataField]
    public float SearchCohesionRange = 12f;

    /// <summary>
    ///     How far from the spot, in tiles, a member holding an area may pick somewhere to stand.
    /// </summary>
    [DataField]
    public float HoldAreaRange = 6f;

    /// <summary>
    ///     The same, shut out of the room. The spot is as close as they can get, and a member should end up there and not just near it.
    /// </summary>
    [DataField]
    public float ShutOutHoldRange = 3f;

    /// <summary>
    ///     How fast members get to a spot outside a room, in tiles a second: at a walk, and not as a plan reckons a sprint.
    /// </summary>
    [DataField]
    public float ShutOutWalkSpeed = 2.5f;

    /// <summary>
    ///     How many members the squad needs for them to stack up outside the room and go in together. Only used with <see cref="CanStackUp"/>.
    /// </summary>
    [DataField]
    public int StackUpMinMembers = 2;

    #endregion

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

    #region Planning

    /// <summary>
    ///     Whether the squad makes a plan for a hostile it can see and cannot get at, rather than leaving each member to it.
    ///         See <see cref="NpcSquadGoap"/>.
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
    ///     Whether a squad that plans (<see cref="Planning"/>), stacked up on a room it believes a lost hostile is in, puts a
    ///         flashbang, a grenade or smoke in ahead of going in, as a plan would: chosen by what the squad last saw of it, and
    ///         only if that was a hostile with a gun. Off, it goes straight in.
    /// </summary>
    [DataField]
    public bool HuntSoftening = true;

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

    #endregion

    #region Fighting

    /// <summary>
    ///     How much members spread out around a hostile they are shooting, from 0 to 1. A firing spot's score is lowered by
    ///         up to this much the closer it is, seen from the hostile, to a squadmate already shooting it. See
    ///         <c>TacticalPositionOperator.CrossfireTargetKey</c>.
    /// </summary>
    [DataField]
    public float Crossfire;

    /// <summary>
    ///     Whether the squad goes forward together on a hostile it is fighting, when it has a moment: the hostile has stopped
    ///         shooting after shooting (reloading, or out), or one of the squad's grenades has just gone off on it. All but one,
    ///         who keeps firing, go in close, each from its own side; everyone, on a grenade. See <see cref="NpcOrderKind.Push"/>.
    /// </summary>
    [DataField]
    public bool Pushing;

    /// <summary>
    ///     How long a hostile that was shooting has to have gone quiet, while in sight, for that to be a moment to push.
    /// </summary>
    [DataField]
    public TimeSpan PushSilence = TimeSpan.FromSeconds(1.2);

    /// <summary>
    ///     How recently it has to have been shooting for going quiet to mean anything: one that never fired is not reloading.
    /// </summary>
    [DataField]
    public TimeSpan PushShotMemory = TimeSpan.FromSeconds(6);

    /// <summary>
    ///     How long after one of the squad's grenades goes off by a hostile it is a moment to push, and how near it, in tiles.
    ///         Long enough for a hostile that ducked from the blast to show again.
    /// </summary>
    [DataField]
    public TimeSpan PushBlastWindow = TimeSpan.FromSeconds(2.5);

    [DataField]
    public float PushBlastRange = 3f;

    /// <summary>
    ///     The furthest a hostile may be from the nearest member fighting it, in tiles, to push on. Further, going forward is
    ///         a long walk in the open.
    /// </summary>
    [DataField]
    public float PushMaxRange = 12f;

    /// <summary>
    ///     How near the hostile a pusher goes, in tiles.
    /// </summary>
    [DataField]
    public float PushStandoff = 2.5f;

    /// <summary>
    ///     How long a push lasts at most. It ends sooner once everyone is there, or the moment the hostile shoots again.
    /// </summary>
    [DataField]
    public TimeSpan PushTime = TimeSpan.FromSeconds(4);

    /// <summary>
    ///     The least time between one push ending and the next.
    /// </summary>
    [DataField]
    public TimeSpan PushCooldown = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     Whether a squad all fighting a hostile from one side sends one member, two with five or more, round its side while
    ///         the rest keep it pinned. See <see cref="NpcOrderKind.Flank"/>.
    /// </summary>
    [DataField]
    public bool Flanking;

    /// <summary>
    ///     How many members have to be fighting the hostile to spare one to flank it.
    /// </summary>
    [DataField]
    public int FlankMinFighters = 3;

    /// <summary>
    ///     The chance, from 0 to 1, that a squad that could flank does. Rolled once each time it could, and a roll that fails
    ///         stands until <see cref="FlankCooldown"/> is up.
    /// </summary>
    [DataField]
    public float FlankChance = 1f;

    /// <summary>
    ///     How narrow, seen from the hostile, the squad has to be for it to be on one side: every member fighting it within this
    ///         arc. In degrees in YAML.
    /// </summary>
    [DataField]
    public Angle FlankArc = Angle.FromDegrees(70);

    /// <summary>
    ///     How far from the hostile, in tiles, a flanker goes.
    /// </summary>
    [DataField]
    public float FlankRange = 5f;

    /// <summary>
    ///     The longest way round a flanker may take, in tiles: further, the fight is over by the time it gets there.
    /// </summary>
    [DataField]
    public float FlankMaxWalk = 32f;

    /// <summary>
    ///     How long a flanker gets to get there. One that has got no nearer after <see cref="FlankProgressTime"/> is given up
    ///         on sooner: it cannot get round that way.
    /// </summary>
    [DataField]
    public TimeSpan FlankTimeout = TimeSpan.FromSeconds(12);

    [DataField]
    public TimeSpan FlankProgressTime = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     The least time between one flank ending and the next.
    /// </summary>
    [DataField]
    public TimeSpan FlankCooldown = TimeSpan.FromSeconds(15);

    /// <summary>
    ///     How many members the squad needs to gather a fight at all. Not tied to <see cref="PushMinFighters"/> or <see cref="FlankMinFighters"/>.
    /// </summary>
    [DataField]
    public int FightMinMembers = 2;

    /// <summary>
    ///     How many members have to be fighting the hostile for the squad to push on a reload.
    /// </summary>
    [DataField]
    public int PushMinFighters = 2;

    /// <summary>
    ///     How many members have to be fighting the hostile for a second flanker to go by another route.
    /// </summary>
    [DataField]
    public int FlankSecondRouteMinFighters = 5;

    /// <summary>
    ///     How long a flank goes on with nobody in the squad in sight of the hostile: the front ducking back into cover for a
    ///         moment, while the flankers are on their way round.
    /// </summary>
    [DataField]
    public TimeSpan FlankSightGrace = TimeSpan.FromSeconds(2);

    /// <summary>
    ///     How long the ways round may take to find before the flank is given up on.
    /// </summary>
    [DataField]
    public TimeSpan FlankProbeTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    ///     How long a squad too spread out to flank is left before it is looked at again.
    /// </summary>
    [DataField]
    public TimeSpan FlankRecheckDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     The least angle between two pushers' ways in, seen from the hostile: so they come at it from around it, and not all
    ///         to one tile. In degrees in YAML.
    /// </summary>
    [DataField]
    public Angle PushSpread = Angle.FromDegrees(25);

    /// <summary>
    ///     How near a live grenade, in tiles, has to be to anyone fighting, or to where one is going, for nobody to go forward or round: about the reach of a frag, and a step.
    /// </summary>
    [DataField]
    public float GrenadeKeepOff = 4f;

    /// <summary>
    ///     How far round the hostile, in tiles, live grenades are looked for.
    /// </summary>
    [DataField]
    public float GrenadeSearchRange = 16f;

    /// <summary>
    ///     How near the hostile, in tiles, a way round may not go; and how near the line from a fighter to it, which is the
    ///         squad's own front.
    /// </summary>
    [DataField]
    public float FlankHostileKeepOff = 3f;

    /// <summary>
    ///     How much dearer a way round is for the share of it the hostile can see: one wholly in its sight costs as much as one
    ///         four times as long out of it at the default. In the open every way is seen, and the shortest goes; on a station, a
    ///         way through maintenance beats one across its front. The last few tiles, where it comes out to shoot, do not count.
    /// </summary>
    [DataField]
    public float FlankExposureCost = 3f;

    /// <summary>
    ///     The least time between a member calling out a push and calling it out again.
    /// </summary>
    [DataField]
    public TimeSpan PushCalloutCooldown = TimeSpan.FromSeconds(8);

    /// <summary>
    ///     The least time between a member calling out a flank and calling it out again.
    /// </summary>
    [DataField]
    public TimeSpan FlankCalloutCooldown = TimeSpan.FromSeconds(10);

    #endregion
}
