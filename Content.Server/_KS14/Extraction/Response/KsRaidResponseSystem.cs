using Content.Server._KS14.Extraction.Announcements;
using Content.Server._KS14.Extraction.Contractors;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Population;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.NPC.Components;
using Content.Server._KS14.NPC.Systems;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Item;
using Content.Shared.Maps;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Content.Shared.Whitelist;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Response;

/// <summary>
///     The site's answer to a raid that goes too far (<see cref="KsRaidResponseComponent"/>): once a raid, the first
///         trigger to fire cuts the facility's power, opens a rift at each of a few insertion sites round the edge, and
///         sends a squad out of each to the centre, which they then hold. Contractors learn of it only from what they
///         see and hear, and from whatever listens to <see cref="KsRaidResponseTriggeredEvent"/>.
/// </summary>
public sealed partial class KsRaidResponseSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] private KsRaidSightSystem _raidSightSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private KsRaidContractorSystem _contractorSystem = default!;
    [Dependency] private NpcFactionSystem _npcFactionSystem = default!;
    [Dependency] private EntityWhitelistSystem _entityWhitelistSystem = default!;
    [Dependency] private NpcSensorSystem _npcSensorSystem = default!;
    [Dependency] private KsRaidTileSystem _raidTileSystem = default!;
    [Dependency] private KsRaidPowerSystem _raidPowerSystem = default!;
    [Dependency] private KsRaidPopulationSystem _raidPopulationSystem = default!;
    [Dependency] private EntityQuery<KsRaidResponseComponent> _responseQuery = default!;
    [Dependency] private EntityQuery<KsRaidResponseStateComponent> _stateQuery = default!;
    [Dependency] private EntityQuery<KsRaidMapComponent> _raidMapQuery = default!;
    [Dependency] private EntityQuery<KsExtractionRuleComponent> _ruleQuery = default!;
    [Dependency] private EntityQuery<KsRaidPowerComponent> _raidPowerQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<ItemComponent> _itemQuery = default!;
    [Dependency] private EntityQuery<NpcSensorsComponent> _sensorsQuery = default!;
    [Dependency] private KsRaidAnnouncementSystem _raidAnnouncementSystem = default!;

    /// <summary>
    ///     Said as the rifts open: with the power cut by the response, or (also with no power to cut) without.
    /// </summary>
    private static readonly LocId IsolationMessage = "ks-extraction-announce-response-isolation";
    private static readonly LocId LockMessage = "ks-extraction-announce-response-lock";

    [SubscribeLocalEvent]
    private void OnRaidStarted(ref KsRaidStartedEvent args)
    {
        if (!_responseQuery.TryComp(args.RuleUid, out var responseComponent)
            || !_raidMapQuery.TryComp(args.RaidMapUid, out var raidMapComponent)
            || !_gridQuery.TryComp(raidMapComponent.GridUid, out var gridComponent))
            return;

        var stateComponent = EnsureComp<KsRaidResponseStateComponent>(args.RaidMapUid);
        stateComponent.RuleUid = args.RuleUid;
        stateComponent.Phase = KsRaidResponsePhase.Armed;
        stateComponent.NextCheck = _gameTiming.CurTime;
        stateComponent.TileZone = _raidTileSystem.GetZoneOfTiles(raidMapComponent, (raidMapComponent.GridUid, gridComponent));
        stateComponent.Centre = KsRaidTileSystem.FindCentre(raidMapComponent);

        WatchItems((args.RaidMapUid, stateComponent, raidMapComponent), responseComponent);
    }

    [SubscribeLocalEvent]
    private void OnRaidEnding(ref KsRaidEndingEvent args)
    {
        if (!_stateQuery.TryComp(args.RaidMapUid, out var stateComponent))
            return;

        stateComponent.Phase = KsRaidResponsePhase.Off;
        foreach (var site in stateComponent.Sites)
        {
            if (site.RiftUid is { } riftUid)
                QueueDel(riftUid);

            site.RiftUid = null;
        }

        UnwatchItems(args.RaidMapUid);
    }

    [SubscribeLocalEvent]
    private void OnDeployed(ref KsRaidDeployedEvent args)
    {
        if (_stateQuery.TryComp(args.RaidMapUid, out var stateComponent))
            stateComponent.Contractors.Add(args.MobUid);
    }

    [SubscribeLocalEvent]
    private void OnExtracted(ref KsRaidExtractedEvent args)
    {
        // The rule has one raid map at a time, besides one being purged.
        var query = EntityQueryEnumerator<KsRaidResponseStateComponent>();
        while (query.MoveNext(out var stateComponent))
        {
            if (stateComponent.RuleUid == args.RuleUid)
                stateComponent.Contractors.Remove(args.MobUid);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _gameTiming.CurTime;
        var query = EntityQueryEnumerator<KsRaidResponseStateComponent, KsRaidMapComponent>();
        while (query.MoveNext(out var mapUid, out var stateComponent, out var raidMapComponent))
        {
            if (!_responseQuery.TryComp(stateComponent.RuleUid, out var responseComponent))
                continue;

            var raid = new Entity<KsRaidResponseStateComponent, KsRaidMapComponent>(mapUid, stateComponent, raidMapComponent);
            switch (stateComponent.Phase)
            {
                case KsRaidResponsePhase.Armed when now >= stateComponent.NextCheck:
                    stateComponent.NextCheck = now + responseComponent.CheckInterval;
                    CheckPolledTriggers(raid, responseComponent);
                    break;
                case KsRaidResponsePhase.Triggered when now >= stateComponent.OpenAt:
                    Open(raid, responseComponent);
                    break;
                case KsRaidResponsePhase.Inbound when now >= stateComponent.ArriveAt:
                    Arrive(raid, responseComponent);
                    break;
                case KsRaidResponsePhase.Deployed when now >= stateComponent.NextCheck:
                    stateComponent.NextCheck = now + responseComponent.CheckInterval;
                    UpdateSquads(raid, responseComponent);
                    break;
            }
        }
    }

    /// <summary>
    ///     Sets the raid map's response off now, as an admin: whatever its triggers, and however little time is left.
    ///         False if the map has no response, or it was already set off (or called off) this raid.
    /// </summary>
    public bool TryFire(EntityUid raidMapUid)
    {
        if (!_stateQuery.TryComp(raidMapUid, out var stateComponent)
            || !_raidMapQuery.TryComp(raidMapUid, out var raidMapComponent)
            || !_responseQuery.TryComp(stateComponent.RuleUid, out var responseComponent))
            return false;

        return Fire((raidMapUid, stateComponent, raidMapComponent), responseComponent, triggerIndex: -1, force: true);
    }

    /// <summary>
    ///     Sets the response off, once a raid: the power cut and the rifts come after <see cref="KsRaidResponseComponent.Delay"/>.
    ///         Unless <paramref name="force"/>d, a raid with less than <see cref="KsRaidResponseComponent.MinRemaining"/>
    ///         left gets no response at all.
    /// </summary>
    private bool Fire(Entity<KsRaidResponseStateComponent, KsRaidMapComponent> raid, KsRaidResponseComponent responseComponent, int triggerIndex, bool force)
    {
        var stateComponent = raid.Comp1;
        if (stateComponent.Phase != KsRaidResponsePhase.Armed)
            return false;

        UnwatchItems(raid.Owner);

        if (!force && GetTimeRemaining(stateComponent.RuleUid) is { } remaining && remaining < responseComponent.MinRemaining)
        {
            stateComponent.Phase = KsRaidResponsePhase.Off;
            Log.Info($"Raid response trigger {triggerIndex} on {ToPrettyString(raid.Owner)} came with {remaining} left; no response this raid.");
            return false;
        }

        var now = _gameTiming.CurTime;
        stateComponent.Phase = KsRaidResponsePhase.Triggered;
        stateComponent.TriggerIndex = triggerIndex;
        stateComponent.OpenAt = now + responseComponent.Delay;
        stateComponent.ArriveAt = stateComponent.OpenAt + responseComponent.TelegraphTime;
        Log.Info($"Raid response set off on {ToPrettyString(raid.Owner)} by trigger {triggerIndex}, raid {raid.Comp2.RaidIndex}.");

        var ev = new KsRaidResponseTriggeredEvent(stateComponent.RuleUid, raid.Owner, triggerIndex, stateComponent.ArriveAt);
        RaiseLocalEvent(ref ev);
        return true;
    }

    /// <summary>
    ///     The open raid's time left; null when the rule is not in a raid.
    /// </summary>
    private TimeSpan? GetTimeRemaining(EntityUid ruleUid)
    {
        if (!_ruleQuery.TryComp(ruleUid, out var ruleComponent) || ruleComponent.Phase != KsRaidPhase.Active)
            return null;

        return ruleComponent.PhaseEnd - _gameTiming.CurTime;
    }

    /// <summary>
    ///     The power cut, the sites and their rifts.
    /// </summary>
    private void Open(Entity<KsRaidResponseStateComponent, KsRaidMapComponent> raid, KsRaidResponseComponent responseComponent)
    {
        var stateComponent = raid.Comp1;
        stateComponent.PowerCut = responseComponent.CutPower ? CutPower(raid.Owner) : KsRaidResponsePowerCut.None;
        if (stateComponent.PowerCut == KsRaidResponsePowerCut.Cut && responseComponent.PowerCutSound != null)
            _audioSystem.PlayGlobal(responseComponent.PowerCutSound, Filter.BroadcastMap(Transform(raid.Owner).MapID), recordReplay: true);

        var announcement = stateComponent.PowerCut == KsRaidResponsePowerCut.Cut ? IsolationMessage : LockMessage;
        _raidAnnouncementSystem.Announce(raid.Owner, KsPopupMessage.Create(announcement), responseComponent.AnnouncementSound);

        stateComponent.Sites = PickSites(raid, responseComponent);
        if (stateComponent.Sites.Count < responseComponent.SquadCount)
            Log.Warning($"Raid response on {ToPrettyString(raid.Owner)} found {stateComponent.Sites.Count} of {responseComponent.SquadCount} insertion sites.");

        if (_gridQuery.TryComp(raid.Comp2.GridUid, out var gridComponent) && responseComponent.Telegraph is { } telegraph)
        {
            foreach (var site in stateComponent.Sites)
            {
                site.RiftUid = SpawnAtPosition(telegraph, _mapSystem.GridTileToLocal(raid.Comp2.GridUid, gridComponent, site.Anchor));
            }
        }

        stateComponent.Phase = KsRaidResponsePhase.Inbound;
    }

    /// <summary>
    ///     Switches the facility's power off through its own generator, so players can switch it back on, unless it is
    ///         down already, by whatever means: then it is left as the players made it.
    /// </summary>
    private KsRaidResponsePowerCut CutPower(EntityUid raidMapUid)
    {
        if (!_raidPowerQuery.HasComp(raidMapUid))
            return KsRaidResponsePowerCut.None;

        if (!_raidPowerSystem.IsPowered(raidMapUid))
            return KsRaidResponsePowerCut.AlreadyDown;

        return _raidPowerSystem.TrySwitchPower(raidMapUid, on: false) ? KsRaidResponsePowerCut.Cut : KsRaidResponsePowerCut.None;
    }
}
