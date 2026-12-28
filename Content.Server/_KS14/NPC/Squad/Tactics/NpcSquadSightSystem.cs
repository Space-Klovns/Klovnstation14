using Content.Server._KS14.NPC.LineOfFire;
using Content.Server._KS14.NPC.Perception;
using Content.Shared.Mobs.Systems;

namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     What a group makes of the hostiles its members are in combat with: whether anyone has a shot, whether it is too hurt to
///         stay, and whether a hostile is still one to deal with. Asked by the plan, and by a hunt a hostile turns up in.
/// </summary>
public sealed partial class NpcSquadSightSystem : EntitySystem
{
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NpcLineOfFireSystem _npcLineOfFireSystem = default!;
    [Dependency] private NpcPerceptionSystem _npcPerceptionSystem = default!;
    [Dependency] private NpcSquadSystem _npcSquadSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    private readonly List<EntityUid> _combatContacts = new();

    /// <summary>
    ///     Whether a member has a shot at a hostile it can see, or can see one and nobody can hit it. The first shot found
    ///         ends the search, so in an ordinary fight this is one ray.
    /// </summary>
    public NpcSquadSight LookForShot(NpcSquadGroup group, out EntityUid targetUid)
    {
        targetUid = default;
        var nearest = float.MaxValue;

        foreach (var memberUid in group.Members)
        {
            FillCombatContacts(memberUid);

            if (_combatContacts.Count == 0)
                continue;

            var memberMapCoordinates = _transformSystem.GetMapCoordinates(memberUid);
            var shotMask = _npcLineOfFireSystem.GetShotMask(memberUid);

            foreach (var hostileUid in _combatContacts)
            {
                if (IsHostileOutOfAction(hostileUid))
                    continue;

                var hostileMapCoordinates = _transformSystem.GetMapCoordinates(hostileUid);
                if (hostileMapCoordinates.MapId != memberMapCoordinates.MapId)
                    continue;

                // A turret is solid, and not in the way of a shot at itself.
                if (_npcLineOfFireSystem.IsClear(memberMapCoordinates, hostileMapCoordinates, shotMask, hostileUid))
                    return NpcSquadSight.HasShot;

                var distance = (hostileMapCoordinates.Position - memberMapCoordinates.Position).LengthSquared();
                if (distance >= nearest)
                    continue;

                nearest = distance;
                targetUid = hostileUid;
            }
        }

        return targetUid.IsValid() ? NpcSquadSight.Stuck : NpcSquadSight.Nothing;
    }

    /// <summary>
    ///     <see cref="LookForShot"/>, asked at most once per <c>UpdateGroup</c>: the answer is kept in
    ///         <see cref="NpcSquadGroup.Sight"/>, which is empty again for the next group.
    /// </summary>
    public NpcSquadSight LookForShotOnce(NpcSquadGroup group, out EntityUid targetUid)
    {
        if (group.Sight is not { } sight)
        {
            sight = LookForShot(group, out group.SightTargetUid);
            group.Sight = sight;
        }

        targetUid = group.SightTargetUid;
        return sight;
    }

    /// <summary>
    ///     Whether the squad is in a fight and too hurt to be in one. Goes by the health left among its members and not by who
    ///         has gone down, so that a squad all carrying wounds pulls back as readily as one that lost a member.
    /// </summary>
    public bool ShouldWithdraw(NpcSquadGroup group, out EntityUid threatUid)
    {
        threatUid = default;

        if (group.Settings.PlanWithdrawHealth <= 0f || group.Members.Count < 2)
            return false;

        var health = 0f;

        foreach (var memberUid in group.Members)
        {
            health += _npcSquadSystem.GetHealthFraction(memberUid);

            if (threatUid.IsValid())
                continue;

            FillCombatContacts(memberUid);

            foreach (var hostileUid in _combatContacts)
            {
                if (IsHostileDown(group, hostileUid))
                    continue;

                threatUid = hostileUid;
                break;
            }
        }

        return threatUid.IsValid() && health / group.Members.Count <= group.Settings.PlanWithdrawHealth;
    }

    /// <summary>
    ///     Whether a plan against <paramref name="hostileUid"/> has nothing left to do: it is gone, down, or known dead.
    ///         The strongest of three tests that are kept apart: see <see cref="IsHostileOutOfAction"/> and
    ///         <see cref="IsHuntedGone"/>.
    /// </summary>
    public bool IsHostileDown(NpcSquadGroup group, EntityUid hostileUid)
    {
        return IsHostileOutOfAction(hostileUid) || AnyoneKnowsDead(group, hostileUid);
    }

    /// <summary>
    ///     Whether <paramref name="hostileUid"/> is gone or down, so no use to look for a shot at. Goes by what is so and not by
    ///         what the members know.
    /// </summary>
    private bool IsHostileOutOfAction(EntityUid hostileUid)
    {
        return TerminatingOrDeleted(hostileUid) || _mobStateSystem.IsIncapacitated(hostileUid);
    }

    /// <summary>
    ///     The hunted hostile is gone, or one of the members knows it is dead - not the moment it dies, out of sight, where none
    ///         of them could know. Not <see cref="IsHostileDown"/> (an incapacitated hostile is still hunted) nor
    ///         <see cref="IsHostileOutOfAction"/> (which does not ask what the members know): the three are kept distinct.
    /// </summary>
    public bool IsHuntedGone(NpcSquadGroup group, EntityUid huntedUid)
    {
        return TerminatingOrDeleted(huntedUid) || AnyoneKnowsDead(group, huntedUid);
    }

    private bool AnyoneKnowsDead(NpcSquadGroup group, EntityUid targetUid)
    {
        foreach (var memberUid in group.Members)
        {
            if (_npcPerceptionSystem.IsKnownDead(memberUid, targetUid))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Refills <see cref="_combatContacts"/> with the hostiles <paramref name="memberUid"/> is in combat with.
    /// </summary>
    private void FillCombatContacts(EntityUid memberUid)
    {
        _combatContacts.Clear();
        _npcPerceptionSystem.GetCombatContacts(memberUid, _combatContacts);
    }
}
