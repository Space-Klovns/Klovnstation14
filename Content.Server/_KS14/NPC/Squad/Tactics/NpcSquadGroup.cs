namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     Whoever <see cref="NpcSquadTacticsSystem"/> is working out orders for right now, a squad or one NPC on its own, and
///         what is true of them for the length of that update.
/// </summary>
/// <remarks>
///     One instance is filled in again for every group on every update, so nothing may keep it, or anything it holds, past
///         the call it was handed to.
/// </remarks>
public sealed class NpcSquadGroup
{
    /// <summary>
    ///     Whoever holds the hunt and issues the orders: the squad, or the lone NPC itself.
    /// </summary>
    public EntityUid IssuerUid { get; private set; }

    /// <summary>
    ///     The squad's leader. Null for an NPC on its own.
    /// </summary>
    public EntityUid? LeaderUid { get; private set; }

    /// <summary>
    ///     The leader's settings, or the lone NPC's own. A hunt, a plan and a charge each keep the ones they were started
    ///         with, which are not these once the leader has changed.
    /// </summary>
    public NpcSquadTacticsSettings Settings { get; private set; } = new();

    public TimeSpan Now { get; private set; }

    /// <summary>
    ///     The members that orders are for. Those in <see cref="Recovering"/> are not among them.
    /// </summary>
    public readonly List<EntityUid> Members = new();

    /// <summary>
    ///     Members taken out of <see cref="Members"/> while their meds work. Still standing where they were, so still in the
    ///         way of a grenade.
    /// </summary>
    public readonly List<EntityUid> Recovering = new();

    /// <summary>
    ///     What <see cref="NpcSquadSightSystem.LookForShotOnce"/> found for this group, or null if it has not been asked yet in this update.
    /// </summary>
    public NpcSquadSight? Sight;

    /// <summary>
    ///     The hostile <see cref="Sight"/> is about.
    /// </summary>
    public EntityUid SightTargetUid;

    /// <summary>
    ///     Who is fighting what. Empty unless this group's fight was gathered.
    /// </summary>
    public readonly NpcSquadFightSnapshot Fight = new();

    /// <summary>
    ///     Empties it of the last group, ready for the next one's <see cref="Members"/>.
    /// </summary>
    public void Clear()
    {
        Members.Clear();
        Recovering.Clear();
        Sight = null;
        SightTargetUid = default;
        Fight.Clear();
    }

    /// <summary>
    ///     Says whose <see cref="Members"/> these are. Comes after they were added, and before anything is worked out for them.
    /// </summary>
    public void SetOwner(EntityUid issuerUid, EntityUid? leaderUid, NpcSquadTacticsSettings settings, TimeSpan now)
    {
        IssuerUid = issuerUid;
        LeaderUid = leaderUid;
        Settings = settings;
        Now = now;
    }

    /// <summary>
    ///     Who walks for the group where it matters: the leader, or the first member for one on its own.
    /// </summary>
    public EntityUid GetWalker(EntityUid? leaderUid)
    {
        return leaderUid ?? Members[0];
    }

    /// <summary>
    ///     Every member, those recovering included: <see cref="Members"/> first, then <see cref="Recovering"/>. Allocates
    ///         nothing.
    /// </summary>
    public EveryMemberEnumerator GetEveryMember()
    {
        return new EveryMemberEnumerator(Members, Recovering);
    }

    public struct EveryMemberEnumerator
    {
        private readonly List<EntityUid> _members;
        private readonly List<EntityUid> _recovering;
        private int _index;

        public EveryMemberEnumerator(List<EntityUid> members, List<EntityUid> recovering)
        {
            _members = members;
            _recovering = recovering;
            _index = 0;
            Current = default;
        }

        public EntityUid Current { get; private set; }

        public EveryMemberEnumerator GetEnumerator()
        {
            return this;
        }

        public bool MoveNext()
        {
            if (_index < _members.Count)
            {
                Current = _members[_index++];
                return true;
            }

            var recoveringIndex = _index - _members.Count;
            if (recoveringIndex >= _recovering.Count)
                return false;

            Current = _recovering[recoveringIndex];
            _index++;
            return true;
        }
    }
}
