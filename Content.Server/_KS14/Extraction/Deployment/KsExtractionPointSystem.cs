using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction.Deployment;

namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     The server's side of the extraction point: networks each point as live while the raid it stands in is open, from
///         the raid opening to its purge, and takes whoever holds on to one long enough out of the raid, to a return
///         point.
/// </summary>
public sealed partial class KsExtractionPointSystem : KsSharedExtractionPointSystem
{
    [Dependency] private KsExtractionRuleSystem _ruleSystem = default!;
    [Dependency] private KsRaidTravelSystem _travelSystem = default!;

    protected override bool TryComplete(Entity<KsExtractionPointComponent> entity, EntityUid userUid)
    {
        return TryExtract(userUid, entity);
    }

    /// <summary>
    ///     Takes the mob to a return point, if the extraction point stands in the open raid. False, and the mob stays,
    ///         otherwise, or when there is no return point or the mob can't be moved. A kind of point that carries the
    ///         mob off itself (<see cref="KsExtractionPointDepartEvent"/>) has it by the time this returns true, and
    ///         takes it back later.
    /// </summary>
    public bool TryExtract(EntityUid mobUid, EntityUid pointUid)
    {
        if (!CanExtract(pointUid, mobUid, out _)
            || Transform(pointUid).MapUid is not { } mapUid
            || !_ruleSystem.IsActiveRaidMap(mapUid)
            || !_ruleSystem.TryPickReturnPoint(out _))
            return false;

        var departEvent = new KsExtractionPointDepartEvent(mobUid);
        RaiseLocalEvent(pointUid, ref departEvent);

        // The point's cargo is taken only once the mob is on its way: a mob that can't leave leaves it where it was.
        return departEvent.Handled || TryCompleteExtraction(mobUid, pointUid, cargoUid: null, takeCargo: true);
    }

    /// <summary>
    ///     What the point sends along with the mob, taken out of the point's keeping (<see cref="KsExtractionPointLoadCargoEvent"/>);
    ///         null for nothing.
    /// </summary>
    public EntityUid? TakeCargo(EntityUid pointUid, EntityUid mobUid)
    {
        var loadEvent = new KsExtractionPointLoadCargoEvent(mobUid);
        RaiseLocalEvent(pointUid, ref loadEvent);
        return loadEvent.CargoUid;
    }

    /// <summary>
    ///     Takes a mob still on its raid map back to a return point and counts the run, for the point it left by. The
    ///         raid need not be open any more: a mob a point accepted while it was may be taken out during the purge, or
    ///         as its rule ends. False, and the mob stays, when the raid is gone, there is no return point or the mob
    ///         can't be moved.
    /// </summary>
    /// <param name="pointUid">
    ///     The point the mob left by; told of the use (<see cref="KsExtractionPointUsedEvent"/>) if it still exists.
    /// </param>
    /// <param name="cargoUid">
    ///     What the point sent along (<see cref="TakeCargo"/>): set down at the mob's feet at the return point, and told
    ///         it was delivered (<see cref="KsExtractionCargoDeliveredEvent"/>). Left where it is if the mob stays.
    /// </param>
    public bool TryCompleteExtraction(EntityUid mobUid, EntityUid pointUid, EntityUid? cargoUid = null)
    {
        return TryCompleteExtraction(mobUid, pointUid, cargoUid, takeCargo: false);
    }

    /// <param name="takeCargo">
    ///     Take the point's cargo (<see cref="TakeCargo"/>) once the mob has gone, in place of <paramref name="cargoUid"/>.
    /// </param>
    private bool TryCompleteExtraction(EntityUid mobUid, EntityUid pointUid, EntityUid? cargoUid, bool takeCargo)
    {
        if (Transform(mobUid).MapUid is not { } mapUid
            || !_ruleSystem.TryGetRule(mapUid, out var rule)
            || !_ruleSystem.TryPickReturnPoint(out var destination)
            || !_travelSystem.TryTravel(mobUid, destination))
            return false;

        if (takeCargo && !TerminatingOrDeleted(pointUid))
            cargoUid = TakeCargo(pointUid, mobUid);

        if (cargoUid is { } cargo && !TerminatingOrDeleted(cargo) && _travelSystem.TryTravel(cargo, destination))
        {
            // Before the run is counted, and whether or not the point still stands.
            var deliveredEvent = new KsExtractionCargoDeliveredEvent(rule.Owner, mobUid, pointUid);
            RaiseLocalEvent(cargo, ref deliveredEvent);
        }

        // Before the run is counted: the point's kind takes what it asked for first.
        if (!TerminatingOrDeleted(pointUid))
        {
            var usedEvent = new KsExtractionPointUsedEvent(rule.Owner, mobUid);
            RaiseLocalEvent(pointUid, ref usedEvent);
        }

        var ev = new KsRaidExtractedEvent(rule.Owner, mobUid);
        RaiseLocalEvent(ref ev);
        return true;
    }

    /// <summary>
    ///     The point is done for good (an escape pod bay whose pod has gone): not live, whatever its raid does.
    /// </summary>
    public void Retire(Entity<KsExtractionPointComponent> entity)
    {
        entity.Comp.Retired = true;
        SetLive(entity, false);
    }

    /// <summary>
    ///     A point placed while its raid is open is live from the start; one placed as the raid map is made waits for
    ///         <see cref="KsRaidStartedEvent"/>.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsExtractionPointComponent> entity, ref MapInitEvent args)
    {
        SetLive(entity, Transform(entity).MapUid is { } mapUid && _ruleSystem.IsActiveRaidMap(mapUid));
    }

    [SubscribeLocalEvent]
    private void OnRaidStarted(ref KsRaidStartedEvent args)
    {
        SetLiveOnMap(args.RaidMapUid, true);
    }

    [SubscribeLocalEvent]
    private void OnRaidEnding(ref KsRaidEndingEvent args)
    {
        SetLiveOnMap(args.RaidMapUid, false);
    }

    /// <summary>
    ///     A raid can also end without a purge, when its rule ends.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRaidEnded(ref KsRaidEndedEvent args)
    {
        SetLiveOnMap(args.RaidMapUid, false);
    }

    /// <summary>
    ///     Every point standing on the raid map, wherever it came from; a few a raid, once a phase.
    /// </summary>
    private void SetLiveOnMap(EntityUid raidMapUid, bool live)
    {
        var query = EntityQueryEnumerator<KsExtractionPointComponent, TransformComponent>();
        while (query.MoveNext(out var pointUid, out var pointComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == raidMapUid)
                SetLive((pointUid, pointComponent), live);
        }
    }
}
