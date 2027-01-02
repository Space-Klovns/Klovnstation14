using Content.Server.GameTicking;
using Content.Server.Shuttles.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Movement.Components;

namespace Content.Server.Shuttles.Systems;

public sealed partial class ArrivalsSystem
{
    /// <summary>
    ///     Whether someone joining this station now would come by arrivals.
    /// </summary>
    public bool KsTakesArrivals(EntityUid stationUid)
    {
        return Enabled &&
               _ticker.RunLevel == GameRunLevel.InRound &&
               HasComp<StationArrivalsComponent>(stationUid);
    }

    /// <summary>
    ///     Gives the arrivals coupon: whoever holds it is put on the station if they stay aboard the shuttle.
    /// </summary>
    /// <param name="rollsLateJoinAntag">
    ///     Whether using up the coupon may make them a late-join antag. A coupon already held keeps its own answer.
    /// </param>
    public void KsHoldForArrival(EntityUid mobUid, bool rollsLateJoinAntag)
    {
        if (!EnsureComp<PendingClockInComponent>(mobUid, out var pendingComponent))
            pendingComponent.KsRollsLateJoinAntag = rollsLateJoinAntag;

        EnsureComp<AutoOrientComponent>(mobUid);

        if (ArrivalsGodmode)
            EnsureComp<GodmodeComponent>(mobUid);
    }

    /// <summary>
    ///     The map of the arrivals terminal, if there is one.
    /// </summary>
    public bool KsTryGetTerminalMap(out EntityUid mapUid)
    {
        mapUid = default;

        if (!TryGetArrivals(out var arrivalsUid) || Transform(arrivalsUid).MapUid is not { } terminalMapUid)
            return false;

        mapUid = terminalMapUid;
        return true;
    }
}
