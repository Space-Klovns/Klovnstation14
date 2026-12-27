using System.Numerics;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad.Tactics.Fight;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Shared._KS14.NPC;
using Content.Shared.Explosion.Components;
using Content.Shared.Trigger.Components;
using Robust.Shared.Containers;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     What a squad does together in a fight, beyond each member fighting its own: going forward on a hostile when it has a
///         moment (<see cref="NpcOrderKind.Push"/>, <see cref="NpcSquadPushSystem"/>), and sending members round the side of
///         one it is all fighting from the front (<see cref="NpcOrderKind.Flank"/>, <see cref="NpcSquadFlankSystem"/>). Both
///         are orders over combat, carried out firing; the rest fight on. Here is what is being fought, when the two are looked
///         at, and what calls them off.
/// </summary>
public sealed partial class NpcSquadTacticsSystem
{
    [Dependency] private NpcSquadPushSystem _npcSquadPushSystem = default!;
    [Dependency] private NpcSquadFlankSystem _npcSquadFlankSystem = default!;

    [Dependency] private SharedContainerSystem _containerSystem = default!;

    [Dependency] private EntityQuery<NpcSquadFightComponent> _fightQuery = default!;

    private readonly List<EntityUid> _fightContacts = new();
    private readonly List<Vector2> _orderSpotPositions = new();

    /// <summary>
    ///     One of <paramref name="memberUid"/>'s grenades has gone off at <paramref name="coordinates"/>: its squad may push on
    ///         a hostile caught by it.
    /// </summary>
    public void NoteBlast(EntityUid memberUid, EntityCoordinates coordinates)
    {
        if (!TryGetIssuer(memberUid, requireLeader: true, out var issuerUid, out var settings))
            return;

        // Only a push goes by a blast.
        if (settings is not { Pushing: true })
            return;

        var fightComponent = EnsureComp<NpcSquadFightComponent>(issuerUid);
        fightComponent.LastBlastAt = _gameTiming.CurTime;
        fightComponent.LastBlastCoordinates = coordinates;
    }

    /// <summary>
    ///     Whether a push or a flank is on, or ways round are being looked for: what has to be kept up or ended even by a squad
    ///         too small to start another.
    /// </summary>
    private bool IsFightLive(EntityUid issuerUid)
    {
        return _fightQuery.TryComp(issuerUid, out var fightComponent) && IsFightLive(fightComponent);
    }

    private static bool IsFightLive(NpcSquadFightComponent fightComponent)
    {
        return fightComponent.PushTargetUid != null || fightComponent.FlankTargetUid != null || fightComponent.FlankProbes.Count > 0;
    }

    /// <summary>
    ///     Starts, keeps up or ends a push and a flank on the hostile most of the squad is fighting, which
    ///         <see cref="GatherFight"/> has just found.
    /// </summary>
    private void UpdateFight(NpcSquadGroup group)
    {
        var fightComponent = EnsureComp<NpcSquadFightComponent>(group.IssuerUid);

        // Only those waiting for their meds have it in sight: nobody to fight it.
        if (!group.Fight.HasFighters)
        {
            _npcSquadPushSystem.EndPush(group, fightComponent);
            _npcSquadFlankSystem.EndFlank(group, fightComponent);
            return;
        }

        fightComponent.LastFoughtAt = group.Now;

        var hostileUid = group.Fight.HostileUid;
        var hostileCoordinates = _transformSystem.GetMapCoordinates(hostileUid);

        // A live grenade about: nobody goes anywhere it is, and anyone on the way already stops. Getting away from it is
        //      each member's own (grenade.yml), and then nothing would send it back into the blast. With nothing going, it
        //      is only looked for where one would start.
        if (IsFightLive(fightComponent) && IsGrenadeAbout(group, fightComponent, hostileCoordinates))
        {
            _npcSquadPushSystem.EndPush(group, fightComponent);
            _npcSquadFlankSystem.EndFlank(group, fightComponent);
            return;
        }

        using (_npcSquadOrderSystem.GivePlanOrders())
        {
            _npcSquadPushSystem.UpdatePush(group, fightComponent, hostileUid, hostileCoordinates);
            _npcSquadFlankSystem.UpdateFlank(group, fightComponent, hostileUid, hostileCoordinates);
        }
    }

    /// <summary>
    ///     Ends a push and a flank, if either is on, for a fight that is over. Only the orders they gave go: one a plan has
    ///         given since stays.
    /// </summary>
    private void EndFight(NpcSquadGroup group)
    {
        if (!_fightQuery.TryComp(group.IssuerUid, out var fightComponent))
            return;

        _npcSquadPushSystem.EndPush(group, fightComponent);
        _npcSquadFlankSystem.EndFlank(group, fightComponent);
    }

    /// <summary>
    ///     Looks at what the group is fighting: whether anyone in it (those waiting for their meds to work too) can see a
    ///         hostile it has reacted to, which is what is returned; and the hostile most of them can, with those members
    ///         (<see cref="NpcSquadFightSnapshot.Fighters"/>), those waiting for their meds left out, all kept in
    ///         <see cref="NpcSquadGroup.Fight"/>.
    /// </summary>
    private bool GatherFight(NpcSquadGroup group)
    {
        var fight = group.Fight;
        var inCombat = false;
        var best = 0;
        foreach (var memberUid in group.Members)
        {
            if (_npcRecoverySystem.IsRecovering(memberUid))
            {
                inCombat = inCombat || _npcPerceptionSystem.InCombatContact(memberUid);
                continue;
            }

            fight.Members.Add(memberUid);
            _fightContacts.Clear();
            _npcPerceptionSystem.GetCombatContacts(memberUid, _fightContacts);
            inCombat = inCombat || _fightContacts.Count > 0;

            foreach (var contactUid in _fightContacts)
            {
                var count = fight.Counts.GetValueOrDefault(contactUid) + 1;
                fight.Counts[contactUid] = count;

                if (count <= best)
                    continue;

                best = count;
                fight.HostileUid = contactUid;
            }
        }

        if (best == 0 || TerminatingOrDeleted(fight.HostileUid))
            return inCombat;

        foreach (var memberUid in fight.Members)
        {
            if (!_npcPerceptionSystem.IsVisible(memberUid, fight.HostileUid))
                continue;

            fight.Fighters.Add(memberUid);
            fight.FighterCoordinates.Add(_transformSystem.GetMapCoordinates(memberUid));
        }

        fight.HasFighters = fight.Fighters.Count > 0;
        return inCombat;
    }

    /// <summary>
    ///     Whether a live grenade - anyone's, the squad's own included - is near enough to a fighter, or to where a pusher or
    ///         flanker is going, to be walked into.
    /// </summary>
    internal bool IsGrenadeAbout(NpcSquadGroup group, NpcSquadFightComponent fightComponent, MapCoordinates hostileCoordinates)
    {
        var settings = group.Settings;
        var orderSpotsKnown = false;

        var enumerator = EntityQueryEnumerator<ActiveTimerTriggerComponent, ExplosiveComponent, TransformComponent>();
        while (enumerator.MoveNext(out var grenadeUid, out _, out _, out var transformComponent))
        {
            if (transformComponent.MapID != hostileCoordinates.MapId || _containerSystem.IsEntityInContainer(grenadeUid))
                continue;

            var grenadePosition = _transformSystem.GetWorldPosition(transformComponent);
            if ((grenadePosition - hostileCoordinates.Position).Length() > settings.GrenadeSearchRange)
                continue;

            for (var i = 0; i < group.Fight.FighterCoordinates.Count; i++)
            {
                if ((group.Fight.FighterCoordinates[i].Position - grenadePosition).Length() <= settings.GrenadeKeepOff)
                    return true;
            }

            if (!orderSpotsKnown)
            {
                orderSpotsKnown = true;
                _orderSpotPositions.Clear();
                AddOrderSpotPositions(fightComponent.Pushers);
                AddOrderSpotPositions(fightComponent.Flankers);
            }

            foreach (var spot in _orderSpotPositions)
            {
                if ((spot - grenadePosition).Length() <= settings.GrenadeKeepOff)
                    return true;
            }
        }

        return false;
    }

    private void AddOrderSpotPositions(List<EntityUid> memberUids)
    {
        foreach (var memberUid in memberUids)
        {
            if (_orderQuery.TryComp(memberUid, out var orderComponent) &&
                orderComponent.Order is { } order &&
                order.Coordinates.IsValid(EntityManager))
                _orderSpotPositions.Add(_transformSystem.ToMapCoordinates(order.Coordinates).Position);
        }
    }

    private static bool IsFightOrder(NpcOrderComponent orderComponent)
    {
        return orderComponent.Order is { Kind: NpcOrderKind.Push or NpcOrderKind.Flank };
    }
}
