using Content.Server.Station.Events;
using Content.Shared.Maps;
using Content.Shared.Station.Components;
using Robust.Shared.EntitySerialization;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Rule;

/// <summary>
///     The hub as a second station: a rule with a <see cref="KsExtractionRuleComponent.HubMap"/> loads it when it starts.
/// </summary>
public sealed partial class KsExtractionRuleSystem
{
    [Dependency] private EntityQuery<StationMemberComponent> _stationMemberQuery = default!;

    /// <summary>
    ///     Notes the rule's hub map and station: the hub an earlier rule loaded from the same map if it still stands
    ///         (a hub is left standing when its rule ends), else the map loaded now, initialised and running whether
    ///         or not the round has loaded its own maps yet.
    /// </summary>
    private void LoadHub(Entity<KsExtractionRuleComponent> rule)
    {
        if (rule.Comp.HubMap is not { } hubMapId)
            return;

        if (TryFindHub(hubMapId, out var standingHub))
        {
            rule.Comp.HubMapUid = standingHub.Owner;
            rule.Comp.HubStationUid = standingHub.Comp.Station;
            Log.Info($"{ToPrettyString(rule):rule} took the standing hub {hubMapId}, map {ToPrettyString(standingHub):map}.");
            return;
        }

        var gameMap = ProtoMan.Index(hubMapId);
        var grids = GameTicker.LoadGameMap(
            gameMap,
            out var mapId,
            DeserializationOptions.Default with { InitializeMaps = true });

        var hubMapUid = _mapSystem.GetMapOrInvalid(mapId);
        rule.Comp.HubMapUid = hubMapUid;

        foreach (var gridUid in grids)
        {
            if (!_stationMemberQuery.TryComp(gridUid, out var stationMemberComponent))
                continue;

            rule.Comp.HubStationUid = stationMemberComponent.Station;
            break;
        }

        var hubComponent = EnsureComp<KsExtractionHubMapComponent>(hubMapUid);
        hubComponent.GameMap = hubMapId;
        hubComponent.Station = rule.Comp.HubStationUid;

        Log.Info($"{ToPrettyString(rule):rule} loaded its hub {hubMapId} as map {mapId}, station {rule.Comp.HubStationUid}.");
    }

    /// <summary>
    ///     A hub station the round loaded itself: each of its grids' maps is marked a hub.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnHubStationPostInit(Entity<KsExtractionHubStationComponent> station, ref StationPostInitEvent args)
    {
        foreach (var gridUid in args.Station.Comp.Grids)
        {
            if (Transform(gridUid).MapUid is not { } mapUid || HasComp<KsExtractionHubMapComponent>(mapUid))
                continue;

            var hubComponent = EnsureComp<KsExtractionHubMapComponent>(mapUid);
            hubComponent.GameMap = station.Comp.GameMap;
            hubComponent.Station = station.Owner;
        }
    }

    /// <summary>
    ///     A hub loaded from <paramref name="hubMapId"/> that still stands.
    /// </summary>
    private bool TryFindHub(ProtoId<GameMapPrototype> hubMapId, out Entity<KsExtractionHubMapComponent> hub)
    {
        var query = AllEntityQuery<KsExtractionHubMapComponent>();
        while (query.MoveNext(out var hubUid, out var hubComponent))
        {
            if (hubComponent.GameMap != hubMapId || TerminatingOrDeleted(hubUid))
                continue;

            hub = (hubUid, hubComponent);
            return true;
        }

        hub = default;
        return false;
    }
}
