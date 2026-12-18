using Content.Server._KS14.Avaria;
using Content.Server.Shuttles.Components;

namespace Content.Server.Shuttles.Systems;

public sealed partial class EmergencyShuttleSystem
{
    [Dependency] private KsAvariaEvacuationSystem _ksAvariaEvacuation = default!;

    private ShuttleDockResult KsDockAvariaShuttle(EntityUid station, StationEmergencyShuttleComponent stationShuttle,
        EntityUid targetGrid, KsAvariaEvacuationComponent destination)
    {
        var placed = _ksAvariaEvacuation.TryPlaceShuttle(stationShuttle.EmergencyShuttle!.Value, targetGrid, destination);
        return new ShuttleDockResult
        {
            Station = (station, stationShuttle),
            TargetGrid = placed ? targetGrid : null,
            ResultType = placed ? ShuttleDockResultType.NoDock : ShuttleDockResultType.GoodLuck,
        };
    }
}
