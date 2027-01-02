using Content.Server._KS14.NPC.Squad.Tactics.Hunt;

namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     Going after a hostile the squad has lost: when it starts, stacking up on the room, going in, and holding it after.
/// </summary>
public sealed partial class NpcSquadTacticsSettings
{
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
    ///     A member with no way in of its own comes up behind those that have one from no further than this, in tiles walked
    ///         round the room. 0: it is left where it is until everyone searches.
    /// </summary>
    [DataField]
    public int MaxFollowDistance = 48;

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

    /// <summary>
    ///     Whether a squad that plans (<see cref="Planning"/>), stacked up on a room it believes a lost hostile is in, puts a
    ///         flashbang, a grenade or smoke in ahead of going in, as a plan would: chosen by what the squad last saw of it, and
    ///         only if that was a hostile with a gun. Off, it goes straight in.
    /// </summary>
    [DataField]
    public bool HuntSoftening = true;
}
