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
    ///         before anyone can be there.
    /// </summary>
    private void WatchItems(Entity<KsRaidResponseStateComponent, KsRaidMapComponent> raid, KsRaidResponseComponent responseComponent)
    {
        if (!responseComponent.Triggers.Exists(trigger => trigger is KsRaidResponseItemTaken)
            || !_gridQuery.TryComp(raid.Comp2.GridUid, out var gridComponent))
            return;

        var watched = new List<(EntityUid Uid, int TriggerIndex)>();
        var query = EntityQueryEnumerator<ItemComponent, TransformComponent>();
        while (query.MoveNext(out var itemUid, out _, out var transformComponent))
        {
            if (transformComponent.MapUid != raid.Owner)
                continue;

            var tile = _mapSystem.WorldToTile(raid.Comp2.GridUid, gridComponent, _transformSystem.GetWorldPosition(transformComponent));
            if (!raid.Comp1.TileZone.TryGetValue(tile, out var zone))
                continue;

            for (var index = 0; index < responseComponent.Triggers.Count; index++)
            {
                if (responseComponent.Triggers[index] is not KsRaidResponseItemTaken itemTaken
                    || zone < ResolveZone(raid.Comp2, itemTaken.MinZone)
                    || !_entityWhitelistSystem.IsWhitelistPassOrNull(itemTaken.Whitelist, itemUid))
                    continue;

                watched.Add((itemUid, index));
                break;
            }
        }

        foreach (var (itemUid, triggerIndex) in watched)
        {
            var watchedComponent = EnsureComp<KsRaidResponseWatchedComponent>(itemUid);
            watchedComponent.RaidMapUid = raid.Owner;
            watchedComponent.TriggerIndex = triggerIndex;
        }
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

    [SubscribeLocalEvent]
    private void OnWatchedInserted(Entity<KsRaidResponseWatchedComponent> entity, ref EntGotInsertedIntoContainerMessage args)
    {
        // Removed with RemCompDeferred: still stored until the end of the tick.
        if (entity.Comp.LifeStage > ComponentLifeStage.Running
            || !TryGetArmed(entity.Comp.RaidMapUid, out var raid, out var responseComponent))
            return;

        var holderUid = args.Container.Owner;
        for (var depth = 0; depth < HolderSearchDepth && holderUid.IsValid(); depth++)
        {
            if (raid.Comp1.Contractors.Contains(holderUid))
            {
                if (IsContractorOnMap(holderUid, raid.Owner))
                    Fire(raid, responseComponent, entity.Comp.TriggerIndex, force: false);

                return;
            }

            holderUid = Transform(holderUid).ParentUid;
        }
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
