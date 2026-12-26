using Content.Server.NPC.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Doors.Components;
using Content.Shared.Weapons.Melee;

namespace Content.Server.NPC.Systems;

/// <summary>
///     What steering does about the doors in its way besides opening them: prying them with its own claws, and smashing.
///         See the Doors part of the npc-htn skill.
/// </summary>
public sealed partial class NPCSteeringSystem
{
    [Dependency] private DamageableSystem _damageableSystem = default!;

    /// <summary>
    ///     Whether any of what is in the way is a door. Open doors collide with nothing, so are not among it, though the
    ///         poly's flags say Door until its chunk is rebuilt.
    /// </summary>
    private bool KsHasDoor(List<EntityUid> obstacleUids)
    {
        foreach (var obstacleUid in obstacleUids)
        {
            if (_doorQuery.HasComponent(obstacleUid))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Pries the first of the doors in the way that gives to it, if any does: false means nothing here is being pried
    ///         or opening, and something else has to be done about them. What the pry says is no help, as it reports a
    ///         refused one, a welded or a blast door, as done; whether there is a do-after is.
    /// </summary>
    private bool KsTryPryDoor(EntityUid uid, List<EntityUid> obstacleUids, out DoAfterId? doAfterId)
    {
        doAfterId = null;

        foreach (var obstacleUid in obstacleUids)
        {
            if (!_doorQuery.TryGetComponent(obstacleUid, out var doorComponent) || doorComponent.State == DoorState.Open)
                continue;

            if (doorComponent.State == DoorState.Opening || KsIsAlreadyPrying(uid, obstacleUid, out doAfterId))
                return true;

            _pryingSystem.TryPry(obstacleUid, uid, out doAfterId, uid);

            // Opening at once is for those whose do-afters take no time.
            if (_doAfter.GetStatus(doAfterId) == DoAfterStatus.Running || doorComponent.State == DoorState.Opening)
                return true;
        }

        doAfterId = null;
        return false;
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> has a do-after on <paramref name="doorUid"/> under way that this steering did not
    ///         start: one from before it was sent somewhere else. A second would be refused as a duplicate.
    /// </summary>
    private bool KsIsAlreadyPrying(EntityUid uid, EntityUid doorUid, out DoAfterId? doAfterId)
    {
        doAfterId = null;
        if (!TryComp<DoAfterComponent>(uid, out var doAfterComponent))
            return false;

        foreach (var doAfter in doAfterComponent.DoAfters.Values)
        {
            if (doAfter.Args.Target != doorUid || doAfter.Cancelled || doAfter.Completed)
                continue;

            doAfterId = doAfter.Id;
            return true;
        }

        return false;
    }

    /// <summary>
    ///     What to hit first of what is in the way: a door, not the counter under it, and else anything, a barricade across
    ///         the door say. Only what a blow gets to, as a firelock takes those meant for an airlock on its tile.
    /// </summary>
    private EntityUid? KsGetSmashTarget(EntityUid uid, MeleeWeaponComponent weaponComponent, List<EntityUid> obstacleUids)
    {
        EntityUid? targetUid = null;

        foreach (var obstacleUid in obstacleUids)
        {
            var isDoor = _doorQuery.HasComponent(obstacleUid);
            if (targetUid != null && !isDoor ||
                !_destructibleQuery.HasComponent(obstacleUid) ||
                !_interaction.InRangeUnobstructed(uid, obstacleUid, weaponComponent.Range))
            {
                continue;
            }

            if (isDoor)
                return obstacleUid;

            targetUid = obstacleUid;
        }

        return targetUid;
    }

    /// <summary>
    ///     Hits <paramref name="targetUid"/> with whatever <paramref name="uid"/> fights with. False if the blow did not
    ///         land, or did nothing: hitting it again would do no more.
    /// </summary>
    private bool KsTrySmash(EntityUid uid, EntityUid weaponUid, MeleeWeaponComponent weaponComponent, EntityUid targetUid)
    {
        var damageBefore = _damageableSystem.GetTotalDamage(targetUid);

        return _melee.AttemptLightAttack(uid, weaponUid, weaponComponent, targetUid) &&
            (TerminatingOrDeleted(targetUid) || _damageableSystem.GetTotalDamage(targetUid) > damageBefore);
    }
}
