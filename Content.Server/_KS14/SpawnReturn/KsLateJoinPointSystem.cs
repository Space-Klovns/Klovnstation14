using Content.Server.Spawners.Components;
using Content.Server.Station.Systems;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._KS14.SpawnReturn;

/// <summary>
///     Picks late-join spawn points that anyone may be put on. Points kept for one job are left out.
/// </summary>
public sealed partial class KsLateJoinPointSystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private StationSystem _stationSystem = default!;

    public bool TryPickOnMap(EntityUid mapUid, out EntityCoordinates coordinates)
    {
        return TryPick(mapUid, stationUid: null, out coordinates);
    }

    public bool TryPickOnStation(EntityUid stationUid, out EntityCoordinates coordinates)
    {
        return TryPick(mapUid: null, stationUid, out coordinates);
    }

    private bool TryPick(EntityUid? mapUid, EntityUid? stationUid, out EntityCoordinates coordinates)
    {
        var candidates = new List<EntityCoordinates>();

        var query = EntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
        while (query.MoveNext(out var pointUid, out var spawnPointComponent, out var transformComponent))
        {
            if (spawnPointComponent.SpawnType != SpawnPointType.LateJoin || spawnPointComponent.PickyLatejoin)
                continue;

            if (mapUid != null && transformComponent.MapUid != mapUid)
                continue;

            if (stationUid != null && _stationSystem.GetOwningStation(pointUid, transformComponent) != stationUid)
                continue;

            candidates.Add(transformComponent.Coordinates);
        }

        if (candidates.Count == 0)
        {
            coordinates = default;
            return false;
        }

        coordinates = _random.Pick(candidates);
        return true;
    }
}
