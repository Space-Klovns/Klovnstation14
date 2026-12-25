namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     What a squad does together in a fight: crossfire, pushing and flanking.
/// </summary>
public sealed partial class NpcSquadTacticsSettings
{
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
}
