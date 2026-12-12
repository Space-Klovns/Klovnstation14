using Content.Shared.Maps;
using Content.Shared.Station.Components;
using Robust.Shared.EntitySerialization;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Rule;

/// <summary>
///     The hub as a second station: a rule with a <see cref="KsExtractionRuleComponent.HubMap"/> loads it when it starts.
/// </summary>
public sealed partial class KsExtractionRuleSystem
{
    [Dependency] private EntityQuery<StationMemberComponent> _stationMemberQuery = default!;

    /// <summary>
    ///     Loads the rule's hub map, initialised and running (the round-start load leaves that to the round, which is
    ///         over by now), and notes its map and station.
    /// </summary>
    private void LoadHub(Entity<KsExtractionRuleComponent> rule)
    {
        if (rule.Comp.HubMap is not { } hubMapId)
            return;

        var gameMap = ProtoMan.Index(hubMapId);
        var grids = GameTicker.LoadGameMap(
            gameMap,
            out var mapId,
            DeserializationOptions.Default with { InitializeMaps = true });

        rule.Comp.HubMapUid = _mapSystem.GetMapOrInvalid(mapId);

        foreach (var gridUid in grids)
        {
            if (!_stationMemberQuery.TryComp(gridUid, out var stationMemberComponent))
                continue;

            rule.Comp.HubStationUid = stationMemberComponent.Station;
            break;
        }

        Log.Info($"{ToPrettyString(rule):rule} loaded its hub {hubMapId} as map {mapId}, station {rule.Comp.HubStationUid}.");
    }
}
