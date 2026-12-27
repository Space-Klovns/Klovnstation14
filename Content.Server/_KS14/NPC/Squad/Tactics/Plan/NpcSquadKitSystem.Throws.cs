using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad.Tactics.Hunt;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Squad.Tactics.Plan;

/// <summary>
///     Who has a flashbang, smoke or a grenade to put into a room, and where a throw would land.
/// </summary>
public sealed partial class NpcSquadKitSystem
{
    /// <summary>
    ///     Within one <c>FindThrowers</c>: whether the aim can be seen from each entrance, by its index.
    /// </summary>
    private readonly Dictionary<int, bool> _entranceAimClear = new();

    /// <summary>
    ///     Finds who, stacked up on a way in, would throw what, and where to: where the hostile is, if a throw would get there,
    ///         and otherwise just inside. A flashbang is for something a flash would reach. A grenade is for somewhere that
    ///         leaves all of them out of the blast, which just inside the door hardly ever does. What the hostile is, and where,
    ///         is <paramref name="target"/>, whose traits are kept on the plan (<see cref="NpcSquadPlan.TargetTraits"/>) for
    ///         the facts and costs that follow.
    /// </summary>
    public void FindThrowers(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadTacticsSettings settings, NpcSofteningTarget target)
    {
        var hunt = plan.Hunt!;

        if (plan.ThrownAt != null)
            return;

        plan.FlashThrow = null;
        plan.FragThrow = null;
        plan.SmokeThrow = null;
        plan.SmokeGasses = false;
        plan.TargetTraits = target.Traits;

        _entranceAimClear.Clear();
        var search = new ThrowerSearch(plan, settings, target);

        foreach (var (memberUid, staging) in hunt.StagedMembers)
        {
            _npcHandsSystem.GetCarried(memberUid, _carried);

            // Where this member's throw would go, worked out when first wanted and then for every item it carries.
            search.ThrowCoordinates = null;

            foreach (var itemUid in _carried)
            {
                if (_flashOnTriggerQuery.HasComp(itemUid))
                {
                    TryPickFlash(ref search, memberUid, staging, itemUid);
                    continue;
                }

                if (_roomSmokeQuery.HasComp(itemUid))
                {
                    TryPickSmoke(group, ref search, memberUid, staging, itemUid);
                    continue;
                }

                TryPickFrag(group, ref search, memberUid, staging, itemUid);
            }
        }
    }

    /// <summary>
    ///     What <see cref="FindThrowers"/> works out lazily as it goes through the staged members and what they carry, so each
    ///         is asked for at most once and only when a throw wants it.
    /// </summary>
    private struct ThrowerSearch
    {
        public readonly NpcSquadPlan Plan;
        public readonly NpcSquadTacticsSettings Settings;
        public readonly NpcSofteningTarget Target;
        public readonly bool CanFlash;

        public bool? SquadOnInternals;
        public bool? SquadSeesThroughSmoke;

        /// <summary>
        ///     Where the current member's throw would go. Reset for each member.
        /// </summary>
        public EntityCoordinates? ThrowCoordinates;

        public ThrowerSearch(NpcSquadPlan plan, NpcSquadTacticsSettings settings, NpcSofteningTarget target)
        {
            Plan = plan;
            Settings = settings;
            Target = target;
            CanFlash = (target.Traits & NpcContactTraits.Flashable) != 0x0;
            SquadOnInternals = null;
            SquadSeesThroughSmoke = null;
            ThrowCoordinates = null;
        }
    }

    /// <summary>
    ///     Takes the flashbang <paramref name="itemUid"/> as the plan's flash throw, if the hostile can be flashed and none is taken yet.
    /// </summary>
    private void TryPickFlash(ref ThrowerSearch search, EntityUid memberUid, NpcHuntStaging staging, EntityUid itemUid)
    {
        var plan = search.Plan;

        if (!search.CanFlash || plan.FlashThrow != null)
            return;

        search.ThrowCoordinates ??= GetThrowCoordinates(plan, search.Target.Aim, memberUid, staging);
        plan.FlashThrow = new NpcSquadThrow(memberUid, itemUid, search.ThrowCoordinates.Value);
    }

    /// <summary>
    ///     Takes the smoke grenade <paramref name="itemUid"/> as the plan's smoke throw, if it suits the hostile and is better
    ///         than the one taken (gas over a screen, and either over nothing).
    /// </summary>
    private void TryPickSmoke(NpcSquadGroup group, ref ThrowerSearch search, EntityUid memberUid, NpcHuntStaging staging, EntityUid itemUid)
    {
        var plan = search.Plan;

        search.SquadOnInternals ??= CanSquadGoOnInternals(group);
        search.SquadSeesThroughSmoke ??= DoesSquadSeeThroughSmoke(group);

        if (plan.SmokeGasses ||
            !TryGetSmokeUse(itemUid, search.Target.Traits, search.SquadOnInternals.Value, search.SquadSeesThroughSmoke.Value, out var gasses) ||
            !(gasses || plan.SmokeThrow == null))
            return;

        search.ThrowCoordinates ??= GetThrowCoordinates(plan, search.Target.Aim, memberUid, staging);
        plan.SmokeThrow = new NpcSquadThrow(memberUid, itemUid, search.ThrowCoordinates.Value);
        plan.SmokeGasses = gasses;
    }

    /// <summary>
    ///     Takes the grenade <paramref name="itemUid"/> as the plan's frag throw, if it is one and the throw leaves everyone clear.
    /// </summary>
    private void TryPickFrag(NpcSquadGroup group, ref ThrowerSearch search, EntityUid memberUid, NpcHuntStaging staging, EntityUid itemUid)
    {
        var plan = search.Plan;

        if (plan.FragThrow != null || !IsGrenade(itemUid))
            return;

        // The view of the aim from the doorway is the same for everyone stacked on that way in.
        if (!_entranceAimClear.TryGetValue(staging.EntranceIndex, out var aimClear))
        {
            aimClear = IsAimClearFromEntrance(plan, search.Target.Aim, staging);
            _entranceAimClear[staging.EntranceIndex] = aimClear;
        }

        EntityCoordinates coordinates;
        if (aimClear)
        {
            coordinates = search.Target.Aim!.Value;
        }
        else
        {
            search.ThrowCoordinates ??= GetThrowCoordinates(plan, search.Target.Aim, memberUid, staging);
            coordinates = search.ThrowCoordinates.Value;
        }

        if (IsClearOfEveryone(group, plan.Hunt!, coordinates, search.Settings.PlanFragClearance))
            plan.FragThrow = new NpcSquadThrow(memberUid, itemUid, coordinates);
    }

    /// <summary>
    ///     Whether <paramref name="itemUid"/> is smoke worth putting in on a hostile like <paramref name="traits"/> says, and if
    ///         so whether it gasses. Nothing known of the hostile, nothing is worth it.
    /// </summary>
    /// <param name="squadOnInternals">Whether every member would go on internals: gas is only offered if so.</param>
    /// <param name="squadSeesThroughSmoke">Whether every member sees through smoke: a screen is only offered if so.</param>
    private bool TryGetSmokeUse(EntityUid itemUid, NpcContactTraits traits, bool squadOnInternals, bool squadSeesThroughSmoke, out bool gasses)
    {
        gasses = false;

        if (!_roomSmokeQuery.HasComp(itemUid) ||
            !_timerTriggerQuery.HasComp(itemUid) ||
            !_smokeOnTriggerQuery.TryComp(itemUid, out var smokeOnTriggerComponent) ||
            (traits & NpcContactTraits.Seen) == 0x0)
            return false;

        if (squadOnInternals &&
            smokeOnTriggerComponent.Solution.Contents.Count > 0 &&
            (traits & NpcContactTraits.Breathes) != 0x0)
        {
            gasses = true;
            return true;
        }

        return squadSeesThroughSmoke &&
            (traits & NpcContactTraits.SeesThroughSmoke) == 0x0 &&
            ProtoMan.TryIndex(smokeOnTriggerComponent.SmokePrototype, out var smokePrototype) &&
            smokePrototype.TryGetComponent<OccluderComponent>(out _, EntityManager.ComponentFactory);
    }

    private bool SeesThroughSmoke(EntityUid uid)
    {
        return _perceptionQuery.TryComp(uid, out var perceptionComponent) && perceptionComponent.SeesThroughSmoke;
    }

    /// <summary>
    ///     Whether every member, those recovering included, sees through smoke.
    /// </summary>
    private bool DoesSquadSeeThroughSmoke(NpcSquadGroup group)
    {
        foreach (var memberUid in group.GetEveryMember())
        {
            if (!SeesThroughSmoke(memberUid))
                return false;
        }

        return true;
    }

    /// <summary>
    ///     Whether every member, those recovering included, would go on internals when told to.
    /// </summary>
    private bool CanSquadGoOnInternals(NpcSquadGroup group)
    {
        foreach (var memberUid in group.GetEveryMember())
        {
            if (!_npcInternalsSystem.CanGoOnInternals(memberUid))
                return false;
        }

        return true;
    }

    /// <summary>
    ///     Where a grenade would land, going by the view from the doorway, which is where it goes in through. Shut or open: a
    ///         plan has to be able to choose this before there is anything to throw it through, and the choice has to hold
    ///         once there is, from wherever the thrower stands beside it.
    /// </summary>
    public EntityCoordinates GetFragLanding(NpcSquadPlan plan, EntityCoordinates? aim, EntityUid memberUid, NpcHuntStaging staging)
    {
        return IsAimClearFromEntrance(plan, aim, staging) ? aim!.Value : GetThrowCoordinates(plan, aim, memberUid, staging);
    }

    private bool IsAimClearFromEntrance(NpcSquadPlan plan, EntityCoordinates? aim, NpcHuntStaging staging)
    {
        var entrance = plan.Hunt!.Entrances[staging.EntranceIndex];

        return aim is { } at &&
            _npcLineOfFireSystem.IsThrowClear(_transformSystem.ToMapCoordinates(entrance.EntryCoordinates), _transformSystem.ToMapCoordinates(at));
    }

    /// <summary>
    ///     At the hostile, if a throw from where <paramref name="memberUid"/> stands would get there, and otherwise just inside.
    /// </summary>
    public EntityCoordinates GetThrowCoordinates(NpcSquadPlan plan, EntityCoordinates? aim, EntityUid memberUid, NpcHuntStaging staging)
    {
        return aim is { } at &&
            _npcLineOfFireSystem.IsThrowClear(_transformSystem.GetMapCoordinates(memberUid), _transformSystem.ToMapCoordinates(at))
                ? at
                : plan.Hunt!.Entrances[staging.EntranceIndex].EntryCoordinates;
    }

    /// <summary>
    ///     Something to throw that blows up. Something that sticks is a charge.
    /// </summary>
    private bool IsGrenade(EntityUid itemUid)
    {
        return _explosiveQuery.HasComp(itemUid) && _timerTriggerQuery.HasComp(itemUid) && !_stickyQuery.HasComp(itemUid);
    }

    /// <summary>
    ///     Whether <paramref name="coordinates"/> is far enough from everyone, going by where each will be standing when it
    ///         matters: on its way in, if it has one.
    /// </summary>
    public bool IsClearOfEveryone(NpcSquadGroup group, NpcHunt hunt, EntityCoordinates coordinates, float clearance)
    {
        foreach (var memberUid in group.Members)
        {
            var standCoordinates = hunt.StagedMembers.TryGetValue(memberUid, out var staging)
                ? hunt.Entrances[staging.EntranceIndex].StageCoordinates
                : Transform(memberUid).Coordinates;

            if (!standCoordinates.TryDistance(EntityManager, _transformSystem, coordinates, out var distance) || distance < clearance)
                return false;
        }

        foreach (var memberUid in group.Recovering)
        {
            if (!Transform(memberUid).Coordinates.TryDistance(EntityManager, _transformSystem, coordinates, out var distance) || distance < clearance)
                return false;
        }

        return true;
    }
}
