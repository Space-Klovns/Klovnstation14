using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared.Item;
using Content.Shared.Mobs;
using Robust.Shared.Containers;

namespace Content.Server._KS14.Extraction.Response;

public sealed partial class KsRaidResponseSystem
{
    /// <summary>
    ///     How many steps up from the container an item went into are walked to find the contractor holding it: a hand,
    ///         a bag in a slot, a box in that bag.
    /// </summary>
    private const int HolderSearchDepth = 4;

    /// <summary>
    ///     The triggers nothing announces: a contractor's place, and the time left.
    /// </summary>
    private void CheckPolledTriggers(Entity<KsRaidResponseStateComponent, KsRaidMapComponent> raid, KsRaidResponseComponent responseComponent)
    {
        for (var index = 0; index < responseComponent.Triggers.Count; index++)
        {
            var fired = responseComponent.Triggers[index] switch
            {
                KsRaidResponseZoneEntered zoneEntered => IsContractorInZone(raid, ResolveZone(raid.Comp2, zoneEntered.Zone)),
                KsRaidResponseTimeRemaining timeRemaining => GetTimeRemaining(raid.Comp1.RuleUid) <= timeRemaining.Remaining,
                _ => false,
            };

            if (fired && Fire(raid, responseComponent, index, force: false))
                return;
        }
    }

    private static int ResolveZone(KsRaidMapComponent raidMapComponent, int zone)
    {
        return zone < 0 ? raidMapComponent.DeepestZone : zone;
    }

    /// <summary>
    ///     Whether a contractor of the raid, alive, stands on a tile of <paramref name="zone"/> or deeper.
    /// </summary>
    private bool IsContractorInZone(Entity<KsRaidResponseStateComponent, KsRaidMapComponent> raid, int zone)
    {
        if (!_gridQuery.TryComp(raid.Comp2.GridUid, out var gridComponent))
            return false;

        foreach (var contractorUid in raid.Comp1.Contractors)
        {
            if (!IsContractorOnMap(contractorUid, raid.Owner))
                continue;

            var tile = _mapSystem.WorldToTile(raid.Comp2.GridUid, gridComponent, _transformSystem.GetWorldPosition(contractorUid));
            if (raid.Comp1.TileZone.TryGetValue(tile, out var tileZone) && tileZone >= zone)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     A contractor still alive and still on the raid map.
    /// </summary>
    private bool IsContractorOnMap(EntityUid contractorUid, EntityUid raidMapUid)
    {
        return !TerminatingOrDeleted(contractorUid)
               && Transform(contractorUid).MapUid == raidMapUid
               && !_mobStateSystem.IsDead(contractorUid);
    }

    // MobStateChangedEvent is a by-value event, so this is a plain broadcast handler.
    [SubscribeLocalEvent]
    private void OnMobStateChanged(MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead
            || Transform(args.Target).MapUid is not { } mapUid
            || !TryGetArmed(mapUid, out var raid, out var responseComponent))
            return;

        for (var index = 0; index < responseComponent.Triggers.Count; index++)
        {
            if (responseComponent.Triggers[index] is not KsRaidResponseGarrisonKilled garrisonKilled
                || !_npcFactionSystem.IsMemberOfAny(args.Target, garrisonKilled.Factions)
                || garrisonKilled.ByContractors && (args.Origin is not { } originUid || !raid.Comp1.Contractors.Contains(originUid)))
                continue;

            if (!raid.Comp1.Killed.TryGetValue(index, out var killed))
                raid.Comp1.Killed[index] = killed = new HashSet<EntityUid>();

            // A mob revived and killed again is one death.
            if (killed.Add(args.Target) && killed.Count >= garrisonKilled.Count && Fire(raid, responseComponent, index, force: false))
                return;
        }
    }

    [SubscribeLocalEvent]
    private void OnRaidPowerChanged(ref KsRaidPowerChangedEvent args)
    {
        if (args.Powered || !TryGetArmed(args.RaidMapUid, out var raid, out var responseComponent))
            return;

        for (var index = 0; index < responseComponent.Triggers.Count; index++)
        {
            if (responseComponent.Triggers[index] is KsRaidResponsePowerLost && Fire(raid, responseComponent, index, force: false))
                return;
        }
    }

    /// <summary>
    ///     Marks every item lying deep enough for an <see cref="KsRaidResponseItemTaken"/> trigger, as the raid opens and
    ///         before anyone can be there, with whatever holds it on the way up to the floor (a crate, a locker): taking
    ///         that is taking the item. Walks the facility grid's own entities, not every item in the game.
    /// </summary>
    private void WatchItems(Entity<KsRaidResponseStateComponent, KsRaidMapComponent> raid, KsRaidResponseComponent responseComponent)
    {
        if (!responseComponent.Triggers.Exists(trigger => trigger is KsRaidResponseItemTaken)
            || !_gridQuery.TryComp(raid.Comp2.GridUid, out var gridComponent))
            return;

        var watched = new List<(EntityUid Uid, int TriggerIndex)>();
        var gridEnumerator = Transform(raid.Comp2.GridUid).ChildEnumerator;
        while (gridEnumerator.MoveNext(out var childUid))
        {
            // Everything on a tile shares its zone: worked out once, for the floor entity.
            var tile = _mapSystem.TileIndicesFor(raid.Comp2.GridUid, gridComponent, Transform(childUid).Coordinates);
            if (raid.Comp1.TileZone.TryGetValue(tile, out var zone))
                WatchTree(raid, responseComponent, childUid, zone, depth: 0, watched);
        }

        foreach (var (uid, triggerIndex) in watched)
        {
            Watch(raid.Owner, uid, triggerIndex);
        }
    }

    /// <summary>
    ///     Finds what to watch at and under <paramref name="uid"/>; returns the trigger watching anything in it, or -1.
    ///         What holds a watched item is watched too, by the same trigger.
    /// </summary>
    private int WatchTree(
        Entity<KsRaidResponseStateComponent, KsRaidMapComponent> raid,
        KsRaidResponseComponent responseComponent,
        EntityUid uid,
        int zone,
        int depth,
        List<(EntityUid Uid, int TriggerIndex)> watched)
    {
        var treeTriggerIndex = -1;
        if (depth < HolderSearchDepth)
        {
            var childEnumerator = Transform(uid).ChildEnumerator;
            while (childEnumerator.MoveNext(out var childUid))
            {
                var childTriggerIndex = WatchTree(raid, responseComponent, childUid, zone, depth + 1, watched);
                if (treeTriggerIndex < 0)
                    treeTriggerIndex = childTriggerIndex;
            }
        }

        if (_itemQuery.HasComp(uid))
        {
            for (var index = 0; index < responseComponent.Triggers.Count; index++)
            {
                if (responseComponent.Triggers[index] is not KsRaidResponseItemTaken itemTaken
                    || zone < ResolveZone(raid.Comp2, itemTaken.MinZone)
                    || !_entityWhitelistSystem.IsWhitelistPassOrNull(itemTaken.Whitelist, uid))
                    continue;

                treeTriggerIndex = index;
                break;
            }
        }

        // Mobs carry things about of their own accord: an NPC holding loot is not the loot taken.
        if (treeTriggerIndex >= 0 && !_mobStateQuery.HasComp(uid))
            watched.Add((uid, treeTriggerIndex));

        return treeTriggerIndex;
    }

    private void Watch(EntityUid raidMapUid, EntityUid uid, int triggerIndex)
    {
        if (TryComp<KsRaidResponseWatchedComponent>(uid, out var existingComponent) && existingComponent.RaidMapUid == raidMapUid)
            return;

        var watchedComponent = EnsureComp<KsRaidResponseWatchedComponent>(uid);
        watchedComponent.RaidMapUid = raidMapUid;
        watchedComponent.TriggerIndex = triggerIndex;
    }

    private void UnwatchItems(EntityUid raidMapUid)
    {
        var query = EntityQueryEnumerator<KsRaidResponseWatchedComponent>();
        while (query.MoveNext(out var itemUid, out var watchedComponent))
        {
            if (watchedComponent.RaidMapUid == raidMapUid)
                RemCompDeferred<KsRaidResponseWatchedComponent>(itemUid);
        }
    }

    /// <summary>
    ///     A watched thing put into something: by a contractor, it is taken; into a crate or bag on the floor, that is
    ///         watched too, so picking it up is taking what is in it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnWatchedInserted(Entity<KsRaidResponseWatchedComponent> entity, ref EntGotInsertedIntoContainerMessage args)
    {
        // Removed with RemCompDeferred: still stored until the end of the tick.
        if (entity.Comp.LifeStage > ComponentLifeStage.Running
            || !TryGetArmed(entity.Comp.RaidMapUid, out var raid, out var responseComponent))
            return;

        var holderUid = args.Container.Owner;
        for (var depth = 0; depth < HolderSearchDepth && holderUid.IsValid() && holderUid != raid.Comp2.GridUid && holderUid != raid.Owner; depth++)
        {
            if (raid.Comp1.Contractors.Contains(holderUid))
            {
                if (IsContractorOnMap(holderUid, raid.Owner))
                    Fire(raid, responseComponent, entity.Comp.TriggerIndex, force: false);

                return;
            }

            if (!_mobStateQuery.HasComp(holderUid))
                Watch(raid.Owner, holderUid, entity.Comp.TriggerIndex);

            holderUid = Transform(holderUid).ParentUid;
        }
    }

    /// <summary>
    ///     A watched thing loose on the floor moved out of the zones its trigger watches: thrown, kicked, or a locker
    ///         with it inside pulled out. Taken, if not by hand.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnWatchedMoved(Entity<KsRaidResponseWatchedComponent> entity, ref MoveEvent args)
    {
        if (entity.Comp.LifeStage > ComponentLifeStage.Running
            || !TryGetArmed(entity.Comp.RaidMapUid, out var raid, out var responseComponent)
            || args.NewPosition.EntityId != raid.Comp2.GridUid
            || responseComponent.Triggers[entity.Comp.TriggerIndex] is not KsRaidResponseItemTaken itemTaken
            || !_gridQuery.TryComp(raid.Comp2.GridUid, out var gridComponent))
            return;

        var tile = _mapSystem.TileIndicesFor(raid.Comp2.GridUid, gridComponent, args.NewPosition);
        if (raid.Comp1.TileZone.TryGetValue(tile, out var zone) && zone < ResolveZone(raid.Comp2, itemTaken.MinZone))
            Fire(raid, responseComponent, entity.Comp.TriggerIndex, force: false);
    }

    /// <summary>
    ///     The raid map's response, while it still waits for a trigger.
    /// </summary>
    private bool TryGetArmed(
        EntityUid raidMapUid,
        out Entity<KsRaidResponseStateComponent, KsRaidMapComponent> raid,
        [NotNullWhen(true)] out KsRaidResponseComponent? responseComponent)
    {
        raid = default;
        responseComponent = null;

        if (!_stateQuery.TryComp(raidMapUid, out var stateComponent)
            || stateComponent.Phase != KsRaidResponsePhase.Armed
            || !_raidMapQuery.TryComp(raidMapUid, out var raidMapComponent)
            || !_responseQuery.TryComp(stateComponent.RuleUid, out responseComponent))
            return false;

        raid = (raidMapUid, stateComponent, raidMapComponent);
        return true;
    }
}
