using System.Numerics;
using Content.Server._KS14.NPC.LineOfFire;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server._KS14.NPC.Voices;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._KS14.NPC;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Squad.Tactics.Fight;

/// <summary>
///     A squad's push: going in close on the hostile it is fighting when it has a moment - it was shooting and has gone
///         quiet (<see cref="NpcGunfireSystem"/>), or one of the squad's own grenades has just gone off on it - while one
///         stays back and keeps firing. <see cref="NpcSquadTacticsSystem"/> says when to look.
/// </summary>
public sealed partial class NpcSquadPushSystem : EntitySystem
{
    [Dependency] private GunSystem _gunSystem = default!;
    [Dependency] private NpcGunfireSystem _npcGunfireSystem = default!;
    [Dependency] private NpcLineOfFireSystem _npcLineOfFireSystem = default!;
    [Dependency] private NpcSquadOrderSystem _npcSquadOrderSystem = default!;
    [Dependency] private NpcSquadTacticsSystem _npcSquadTacticsSystem = default!;
    [Dependency] private NpcStandSpotSystem _npcStandSpotSystem = default!;
    [Dependency] private NpcVoiceSystem _npcVoiceSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<NpcOrderComponent> _orderQuery = default!;

    private static readonly Angle[] StandSpotTurns =
        [Angle.Zero, Angle.FromDegrees(15), Angle.FromDegrees(-15), Angle.FromDegrees(30), Angle.FromDegrees(-30)];

    /// <summary>
    ///     Within one <see cref="StartPush"/>: each pusher's index in <see cref="NpcSquadFightSnapshot.Fighters"/>, and which way from the hostile
    ///         it goes in from, relative to the way the pushers are from it on the whole.
    /// </summary>
    private readonly List<(int Index, Angle Bearing)> _pushBearings = new();
    public void UpdatePush(NpcSquadGroup group, NpcSquadFightComponent fightComponent, EntityUid hostileUid, MapCoordinates hostileCoordinates)
    {
        if (fightComponent.PushTargetUid is { } pushedUid)
        {
            // Over once they are all there, or it has gone on long enough; or the moment it shoots again, as it has reloaded.
            //      Not on a blast: one that fires back half dazed is what the push is for.
            if (pushedUid != hostileUid ||
                group.Now - fightComponent.PushStartedAt >= group.Settings.PushTime ||
                !fightComponent.PushOnBlast && _npcGunfireSystem.TryGetLastShot(pushedUid, out var lastShotAt) && lastShotAt >= fightComponent.PushStartedAt ||
                HaveAllArrived(fightComponent.Pushers))
                EndPush(group, fightComponent);

            return;
        }

        if (!group.Settings.Pushing || fightComponent.FlankTargetUid != null)
            return;

        // A squad grenade going off by it is a moment worth the push whatever the cooldown says (the grenades have their own),
        //      and wants nobody hanging back to keep firing: one member in sight of it is enough, as the rest are going in on
        //      the blast already (NpcGrenadePusher, grenade_throw.yml). A reload is two at least, and one stays.
        var blast = IsBlastWindow(group, fightComponent, hostileCoordinates);

        if (!blast && (group.Now < fightComponent.NextPushAt || group.Fight.Fighters.Count < group.Settings.PushMinFighters || !IsReloadWindow(group, hostileUid)) ||
            group.Fight.GetNearestFighterDistance(hostileCoordinates) > group.Settings.PushMaxRange ||
            _npcSquadTacticsSystem.IsGrenadeAbout(group, fightComponent, hostileCoordinates))
            return;

        // A reload is only worth rushing if somebody could shoot it meanwhile: seen through glass, the push would end at
        //      the glass. No cooldown, so the moment one gets a shot it is looked at again. A blast goes in on the grenade.
        if (!blast && !group.Fight.AnyFighterHasShot(_gunSystem, _npcLineOfFireSystem, hostileUid, hostileCoordinates))
            return;

        StartPush(group, fightComponent, hostileUid, hostileCoordinates, blast);
    }

    /// <summary>
    ///     Whether <paramref name="hostileUid"/> was shooting a moment ago and has gone quiet: reloading, or out.
    /// </summary>
    private bool IsReloadWindow(NpcSquadGroup group, EntityUid hostileUid)
    {
        if (!_npcGunfireSystem.TryGetLastShot(hostileUid, out var lastShotAt))
            return false;

        var quiet = group.Now - lastShotAt;
        return quiet >= group.Settings.PushSilence && quiet <= group.Settings.PushShotMemory;
    }

    /// <summary>
    ///     Whether one of the squad's grenades has just gone off by the hostile.
    /// </summary>
    private bool IsBlastWindow(NpcSquadGroup group, NpcSquadFightComponent fightComponent, MapCoordinates hostileCoordinates)
    {
        if (group.Now - fightComponent.LastBlastAt > group.Settings.PushBlastWindow || !fightComponent.LastBlastCoordinates.IsValid(EntityManager))
            return false;

        var blastCoordinates = _transformSystem.ToMapCoordinates(fightComponent.LastBlastCoordinates);
        return blastCoordinates.MapId == hostileCoordinates.MapId &&
            (blastCoordinates.Position - hostileCoordinates.Position).Length() <= group.Settings.PushBlastRange;
    }

    /// <summary>
    ///     Every fighter but the one furthest back goes in close, each from its own side; that one keeps firing.
    /// </summary>
    private void StartPush(NpcSquadGroup group,
        NpcSquadFightComponent fightComponent,
        EntityUid hostileUid,
        MapCoordinates hostileCoordinates,
        bool onBlast)
    {
        group.Fight.EnsureFighterTraits(_gunSystem, _npcLineOfFireSystem);
        var anchorIndex = onBlast ? -1 : group.Fight.GetFurthestFighterIndex(hostileCoordinates);

        var pusherBearing = GetPusherBearing(group.Fight, hostileCoordinates, anchorIndex);
        SpreadPushBearings(group, hostileCoordinates, anchorIndex, pusherBearing);

        fightComponent.Pushers.Clear();
        foreach (var (pusherIndex, bearing) in _pushBearings)
        {
            var pusherUid = group.Fight.Fighters[pusherIndex];
            if (!_npcStandSpotSystem.TryFindStandSpot(group.Fight.FighterShotMasks[pusherIndex], hostileCoordinates, pusherBearing + bearing, group.Settings.PushStandoff, StandSpotTurns, out var spot))
                continue;

            _npcSquadOrderSystem.SetOrder(pusherUid, group.IssuerUid, NpcOrderKind.Push, spot, Angle.Zero, NpcSquadOrderSystem.FightOrderRange, hostileUid, group.Now);
            fightComponent.Pushers.Add(pusherUid);
        }

        if (fightComponent.Pushers.Count == 0)
        {
            fightComponent.NextPushAt = group.Now + group.Settings.PushCooldown;
            return;
        }

        fightComponent.PushTargetUid = hostileUid;
        fightComponent.PushStartedAt = group.Now;
        fightComponent.PushOnBlast = onBlast;

        // One push to a blast: one that is over quickly, everyone there, does not start another on the same one.
        if (onBlast)
            fightComponent.LastBlastAt = TimeSpan.Zero;

        var speakerUid = group.LeaderUid is { } leader && group.Fight.Fighters.Contains(leader) ? leader : fightComponent.Pushers[0];
        _npcVoiceSystem.TrySpeakCallout(speakerUid, NpcCallout.Push, group.Settings.PushCalloutCooldown);
    }

    /// <summary>
    ///     The way the pushers are from the hostile on the whole, which the bearings they go in by are kept relative to.
    /// </summary>
    private Angle GetPusherBearing(NpcSquadFightSnapshot fight, MapCoordinates hostileCoordinates, int anchorIndex)
    {
        // Bearings are kept relative to the way the pushers are from the hostile on the whole, and put in order by that: so
        //      the place where angles wrap round is behind the hostile from them, where nobody is. In order by the plain
        //      angle, two either side of due west (179 and -179 degrees) were a turn apart, and went to the same tile.
        var pusherSum = Vector2.Zero;
        for (var i = 0; i < fight.Fighters.Count; i++)
        {
            if (i == anchorIndex || !fight.FighterArmed[i])
                continue;

            var offset = fight.FighterCoordinates[i].Position - hostileCoordinates.Position;
            if (offset.LengthSquared() > 0.0001f)
                pusherSum += Vector2.Normalize(offset);
        }

        return pusherSum.LengthSquared() > 0.0001f ? pusherSum.ToAngle() : Angle.Zero;
    }

    /// <summary>
    ///     Fills <see cref="_pushBearings"/> with each pusher's bearing from the hostile, relative to
    ///         <paramref name="pusherBearing"/>, in order, and spread so that no two are closer than <see cref="NpcSquadTacticsSettings.PushSpread"/>.
    /// </summary>
    private void SpreadPushBearings(NpcSquadGroup group, MapCoordinates hostileCoordinates, int anchorIndex, Angle pusherBearing)
    {
        _pushBearings.Clear();
        for (var i = 0; i < group.Fight.Fighters.Count; i++)
        {
            if (i == anchorIndex || !group.Fight.FighterArmed[i])
                continue;

            var offset = group.Fight.FighterCoordinates[i].Position - hostileCoordinates.Position;
            _pushBearings.Add((i, Angle.ShortestDistance(pusherBearing, offset.ToAngle())));
        }

        // Spread round it: no two closer than PushSpread, seen from the hostile.
        _pushBearings.Sort(static (a, b) => a.Bearing.Theta.CompareTo(b.Bearing.Theta));
        for (var i = 1; i < _pushBearings.Count; i++)
        {
            if (_pushBearings[i].Bearing.Theta - _pushBearings[i - 1].Bearing.Theta < group.Settings.PushSpread.Theta)
                _pushBearings[i] = (_pushBearings[i].Index, _pushBearings[i - 1].Bearing + group.Settings.PushSpread);
        }
    }

    public void EndPush(NpcSquadGroup group, NpcSquadFightComponent fightComponent)
    {
        if (fightComponent.PushTargetUid == null)
            return;

        foreach (var pusherUid in fightComponent.Pushers)
        {
            _npcSquadOrderSystem.ClearFightOrder(pusherUid, group.IssuerUid);
        }

        fightComponent.Pushers.Clear();
        fightComponent.PushTargetUid = null;
        fightComponent.NextPushAt = group.Now + group.Settings.PushCooldown;
    }

    private bool HaveAllArrived(List<EntityUid> memberUids)
    {
        foreach (var memberUid in memberUids)
        {
            if (!_orderQuery.TryComp(memberUid, out var orderComponent) || orderComponent.Order is not { } order)
                continue;

            if (_npcStandSpotSystem.GetDistance(memberUid, order.Coordinates) > NpcSquadOrderSystem.FightOrderRange + 0.5f)
                return false;
        }

        return true;
    }
}
