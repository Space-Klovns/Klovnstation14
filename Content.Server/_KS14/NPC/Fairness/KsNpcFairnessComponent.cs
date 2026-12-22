using System.Numerics;

namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     What makes a raid NPC fight like someone a player can beat: one settings block per behaviour, each read by its
///         own system. An NPC without it fights as it always has, so only the raid's NPCs are given it (their
///         prototypes, and the Redacted through <c>KsRaidResponse.arrivalComponents</c>); turrets never.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsNpcDrawSystem), typeof(KsNpcAimSystem), typeof(KsNpcFireTurnSystem), typeof(KsNpcSurviveSystem), typeof(KsNpcLoneSurvivorSystem), typeof(KsNpcSoloSystem),
    typeof(KsNpcHesitationSystem), typeof(KsNpcCompanySystem), typeof(KsNpcOpenReloadSystem), typeof(KsNpcBurstSystem))]
public sealed partial class KsNpcFairnessComponent : Component
{
    /// <summary>
    ///     A beat to shout and raise the weapon before the first shot. See <see cref="KsNpcDrawSystem"/>.
    /// </summary>
    [DataField, AlwaysPushInheritance]
    public KsNpcDrawSettings Draw = new();

    /// <summary>
    ///     Aim that goes wide early in a burst, follows a changing target late and suffers under fire. Null for none: the NPC
    ///         aims exactly. See <see cref="KsNpcAimSystem"/>.
    /// </summary>
    [DataField, AlwaysPushInheritance]
    public KsNpcAimSettings? Aim;

    /// <summary>
    ///     Fires a few rounds at range, then pauses, rather than emptying the magazine. Null for none: it fires at the gun's
    ///         full rate. See <see cref="KsNpcBurstSystem"/>.
    /// </summary>
    [DataField, AlwaysPushInheritance]
    public KsNpcBurstSettings? Burst;

    /// <summary>
    ///     How many such NPCs may shoot one target at once. Null for no limit: it fires whenever it can. See
    ///         <see cref="KsNpcFireTurnSystem"/>.
    /// </summary>
    [DataField, AlwaysPushInheritance]
    public KsNpcFireTurnSettings? FireTurns;

    /// <summary>
    ///     Breaking off to cover, badly hurt, and holding there a while. Null for none: it fights on however hurt it is. See
    ///         <see cref="KsNpcSurviveSystem"/>.
    /// </summary>
    [DataField, AlwaysPushInheritance]
    public KsNpcSurviveSettings? Survive;

    /// <summary>
    ///     Mistakes a player can see: reloading in the open, freezing when a comrade drops. Null for none. See
    ///         <see cref="KsNpcOpenReloadSystem"/> and <see cref="KsNpcHesitationSystem"/>.
    /// </summary>
    [DataField, AlwaysPushInheritance]
    public KsNpcMistakesSettings? Mistakes;

    /// <summary>
    ///     Firing, some of the time, with a friend in the way. Null for never: it holds the shot, as any NPC does. See
    ///         <see cref="KsNpcFriendlyFireSystem"/>.
    /// </summary>
    [DataField, AlwaysPushInheritance]
    public KsNpcFriendlyFireSettings? FriendlyFire;

    /// <summary>
    ///     Defending, strategic play when always on its own: cover with a line of fire, falling back, watching the way in.
    ///         Null for none: it fights alone as it does in company. See <see cref="KsNpcSoloSystem"/>.
    /// </summary>
    [DataField, AlwaysPushInheritance]
    public KsNpcSoloSettings? Solo;

    /// <summary>
    ///     How old <see cref="HasCompanySolo"/> and <see cref="HasCompanyAlone"/> may get before they are worked out again, when
    ///         asked: how late it notices a friend walking up or away. One arriving, leaving or going down is noticed at once.
    ///         See <see cref="KsNpcCompanySystem"/>.
    /// </summary>
    [DataField]
    public TimeSpan CompanyInterval = TimeSpan.FromSeconds(0.2);

    // Runtime state below: not saved, not settable from VV.

    /// <summary>
    ///     The target it last drew on.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? DrawTarget;

    /// <summary>
    ///     When it may first fire at <see cref="DrawTarget"/>.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan DrawReadyAt;

    /// <summary>
    ///     When it last had <see cref="DrawTarget"/> in sight.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan LastSeenAt;

    /// <summary>
    ///     The target <see cref="AimEstimatedVelocity"/> and the burst below are about.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? AimTarget;

    /// <summary>
    ///     How fast the NPC believes <see cref="AimTarget"/> is moving: its real velocity, followed late.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Vector2 AimEstimatedVelocity;

    /// <summary>
    ///     When <see cref="AimEstimatedVelocity"/> was last brought up to date.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan AimUpdatedAt;

    /// <summary>
    ///     When the burst it is firing began: its first shot after a pause.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan BurstStartedAt;

    /// <summary>
    ///     When it last took a shot.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan LastShotAt;

    /// <summary>
    ///     The gun's <c>NextFire</c> when the current shot was rolled: a different value is a new shot.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan? RolledNextFire;

    /// <summary>
    ///     This shot's share of the spread, from -1 to 1, rolled once per shot.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public float AimRoll;

    /// <summary>
    ///     The target it holds a fire turn on, if any: given up when it takes one on another.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? FireTurnTarget;

    /// <summary>
    ///     When it began being refused a turn, without a break of <see cref="KsNpcFireTurnSettings.WaitMemory"/>.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan TurnRefusedSince;

    /// <summary>
    ///     When it was last refused a turn.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan TurnRefusedAt;

    /// <summary>
    ///     The soonest it may break off again: the end of its last hold, plus <see cref="KsNpcSurviveSettings.RearmTime"/>.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan BreakOffReadyAt;

    /// <summary>
    ///     The soonest it may look for cover to break off to again, after a search that found none
    ///         (<see cref="KsNpcSurviveSettings.CoverSearchRetryTime"/>): until then it is not due to break off, so the
    ///         search is not run on every replan.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan BreakOffSearchReadyAt;

    /// <summary>
    ///     The soonest it may retreat alone again: the end of its last lone hold, plus
    ///         <see cref="KsNpcSurviveSettings.LoneRearmTime"/>.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan LoneRetreatReadyAt;

    /// <summary>
    ///     When it became a lone survivor: a friendly NPC went down within <see cref="KsNpcSurviveSettings.AloneRange"/> and left
    ///         it no living ally within it (<see cref="KsNpcLoneSurvivorSystem"/>). Null: no survivor, or it had company then.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan? LoneSurvivorSince;

    /// <summary>
    ///     The soonest a solo NPC looks for cover with a line of fire again (<see cref="KsNpcSoloSettings.CoverInterval"/>).
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan SoloCoverReadyAt;

    /// <summary>
    ///     The soonest a solo NPC gives ground again (<see cref="KsNpcSoloSettings.FallBackInterval"/>).
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan SoloFallBackReadyAt;

    /// <summary>
    ///     The soonest a solo NPC sets up a watch again: the end of its last one plus
    ///         <see cref="KsNpcSoloSettings.AmbushRearmTime"/>.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan SoloAmbushReadyAt;

    /// <summary>
    ///     Until when it holds fire, shaken by a comrade dropping near it (<see cref="KsNpcHesitationSystem"/>).
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan HesitateUntil;

    /// <summary>
    ///     When its magazine last ran dry and <see cref="KsNpcMistakesSettings.OpenReloadChance"/> was rolled for it
    ///         (<see cref="KsNpcOpenReloadSystem"/>). Null: never.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan? OpenReloadRolledAt;

    /// <summary>
    ///     What that roll came out as: whether it reloads where it stands.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public bool OpenReload;

    /// <summary>
    ///     When <see cref="HasCompanySolo"/> and <see cref="HasCompanyAlone"/> are next worked out, if asked
    ///         (<see cref="KsNpcCompanySystem"/>).
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan NextCompanyCheck;

    /// <summary>
    ///     Whether a living friendly fairness NPC was within <see cref="KsNpcSoloSettings.CompanyRange"/> at the last check.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public bool HasCompanySolo;

    /// <summary>
    ///     Whether a living friendly fairness NPC was within <see cref="KsNpcSurviveSettings.AloneRange"/> at the last check.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public bool HasCompanyAlone;

    /// <summary>
    ///     How many rounds are left in the burst it is firing. Zero: the next round starts a new burst
    ///         (<see cref="KsNpcBurstSystem"/>).
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public int BurstRoundsLeft;

    /// <summary>
    ///     Until when it holds fire between bursts.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan BurstPausedUntil;

    /// <summary>
    ///     When it last fired a round in a burst: a long gap since ends the burst it was in (a new fight starts a new one).
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan BurstLastShotAt;
}
