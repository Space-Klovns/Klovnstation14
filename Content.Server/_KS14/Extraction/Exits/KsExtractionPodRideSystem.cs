using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.SupplyPod;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Containers;

namespace Content.Server._KS14.Extraction.Exits;

/// <summary>
///     A pod's ride out of the raid (<see cref="KsExtractionPodComponent"/>): the contractor a point accepts boards a pod
///         on the point's tile, with the point's cargo if it sends any, the pod climbs away, and the extraction finishes
///         at the top of the climb, the Pobeg picking the pod up outside. A passenger that died on the way, or whose pod
///         was deleted under it, is set down on the point instead, cargo and all; one aboard when the purge starts, or
///         when the raid is torn down without one (its rule ending), is taken out at once.
/// </summary>
public sealed partial class KsExtractionPodRideSystem : EntitySystem
{
    [Dependency] private SupplyPodSystem _supplyPodSystem = default!;
    [Dependency] private KsExtractionPointSystem _extractionPointSystem = default!;
    [Dependency] private KsRaidTravelSystem _travelSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;

    [SubscribeLocalEvent]
    private void OnExtractionPointDepart(Entity<KsExtractionPodComponent> entity, ref KsExtractionPointDepartEvent args)
    {
        // A mob that can't be let go of can't leave by any way: refused, by the extraction at once failing the same way.
        if (args.Handled || !_travelSystem.TryLetGo(args.MobUid))
            return;

        var podUid = _supplyPodSystem.SpawnUnlaunchedPod(entity.Comp.PodPrototype, Transform(entity).Coordinates);
        if (!TryBoard(podUid, args.MobUid) || !_supplyPodSystem.TryLaunchPod(podUid, departs: true))
        {
            Log.Error($"{ToPrettyString(entity)} could not send {ToPrettyString(args.MobUid)} off in {ToPrettyString(podUid)}; extracting at once.");
            SetDown(podUid, KsExtractionPodRideComponent.PassengerContainerId, args.MobUid);

            Del(podUid);
            return;
        }

        var rideComponent = AddComp<KsExtractionPodRideComponent>(podUid);
        rideComponent.PassengerUid = args.MobUid;
        rideComponent.PointUid = entity.Owner;
        // Only once the pod is away: a failed launch leaves the cargo with the point, for the extraction at once.
        rideComponent.CargoUid = LoadCargo(podUid, entity.Owner, args.MobUid);
        args.Handled = true;
    }

    private bool TryBoard(EntityUid podUid, EntityUid passengerUid)
    {
        var container = _containerSystem.EnsureContainer<ContainerSlot>(podUid, KsExtractionPodRideComponent.PassengerContainerId);
        return _travelSystem.TryLetGo(passengerUid) && _containerSystem.Insert(passengerUid, container);
    }

    /// <summary>
    ///     Takes the point's cargo aboard. Cargo that won't go in stays where the point put it, on its tile.
    /// </summary>
    private EntityUid? LoadCargo(EntityUid podUid, EntityUid pointUid, EntityUid passengerUid)
    {
        if (_extractionPointSystem.TakeCargo(pointUid, passengerUid) is not { } cargoUid)
            return null;

        var container = _containerSystem.EnsureContainer<ContainerSlot>(podUid, KsExtractionPodRideComponent.CargoContainerId);
        if (_containerSystem.Insert(cargoUid, container))
            return cargoUid;

        Log.Error($"{ToPrettyString(podUid)} could not take {ToPrettyString(cargoUid)} aboard; it stays on {ToPrettyString(pointUid)}.");
        return null;
    }

    [SubscribeLocalEvent]
    private void OnDeparted(Entity<KsExtractionPodRideComponent> entity, ref KsSupplyPodDepartedEvent args)
    {
        Finish(entity);
    }

    /// <summary>
    ///     The contractor boarded while the raid was open; the rest of the climb is only the sight of it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRaidEnding(ref KsRaidEndingEvent args)
    {
        FinishAllOnMap(args.RaidMapUid);
    }

    /// <summary>
    ///     A raid torn down with no purge before (its rule ending) takes its climbing passengers out as the purge would,
    ///         before its bodies are killed and ghosted. After a purge there is none left.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRaidTearingDown(ref KsRaidTearingDownEvent args)
    {
        FinishAllOnMap(args.RaidMapUid);
    }

    private void FinishAllOnMap(EntityUid raidMapUid)
    {
        // Finishing removes the ride deferred, so the enumeration holds; a finished one is skipped.
        var query = EntityQueryEnumerator<KsExtractionPodRideComponent, TransformComponent>();
        while (query.MoveNext(out var podUid, out var rideComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == raidMapUid)
                Finish((podUid, rideComponent));
        }
    }

    /// <summary>
    ///     A pod deleted mid-climb sets its passenger and cargo down rather than take them along. Not on
    ///         <c>ComponentShutdown</c>: a deleted entity's children, contained ones included, are deleted before its
    ///         components shut down. Not when the whole map goes: the raid's teardown has killed and ghosted every body on
    ///         it already.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnTerminating(Entity<KsExtractionPodRideComponent> entity, ref EntityTerminatingEvent args)
    {
        if (IsFinished(entity) || Transform(entity).MapUid is { } mapUid && TerminatingOrDeleted(mapUid))
            return;

        var passengerUid = entity.Comp.PassengerUid;
        var cargoUid = entity.Comp.CargoUid;
        RemCompDeferred(entity.Owner, entity.Comp);
        SetDown(entity.Owner, KsExtractionPodRideComponent.PassengerContainerId, passengerUid);
        SetDown(entity.Owner, KsExtractionPodRideComponent.CargoContainerId, cargoUid);
    }

    /// <summary>
    ///     Takes a living passenger out of the raid, cargo along, or sets down one that can't be, cargo beside it. Once:
    ///         the ride is over after, its component shut down at once and removed at the end of the tick.
    /// </summary>
    private void Finish(Entity<KsExtractionPodRideComponent> pod)
    {
        if (IsFinished(pod))
            return;

        var passengerUid = pod.Comp.PassengerUid;
        var pointUid = pod.Comp.PointUid;
        var cargoUid = pod.Comp.CargoUid;
        RemCompDeferred(pod.Owner, pod.Comp);

        if (!SetDown(pod.Owner, KsExtractionPodRideComponent.CargoContainerId, cargoUid))
            cargoUid = null;

        // Alive or critical, as a contractor counts as present; a body stays in the raid with what it carried.
        if (!SetDown(pod.Owner, KsExtractionPodRideComponent.PassengerContainerId, passengerUid)
            || _mobStateSystem.IsDead(passengerUid))
            return;

        if (!_extractionPointSystem.TryCompleteExtraction(passengerUid, pointUid, cargoUid))
            Log.Warning($"{ToPrettyString(passengerUid)} could not be extracted from {ToPrettyString(pod.Owner)}, and is left on its point.");
    }

    /// <summary>
    ///     A ride finished this tick still has its component until the end of it, shut down.
    /// </summary>
    private static bool IsFinished(Entity<KsExtractionPodRideComponent> pod)
    {
        return pod.Comp.LifeStage > ComponentLifeStage.Running;
    }

    /// <summary>
    ///     Takes what is in one of the pod's slots out, onto the tile the pod stands on (on the server, the point's for the
    ///         whole climb). False if it is no longer aboard: gibbed, deleted, or taken out by other means.
    /// </summary>
    private bool SetDown(EntityUid podUid, string containerId, EntityUid? containedUid)
    {
        return containedUid is { } uid
               && !TerminatingOrDeleted(uid)
               && _containerSystem.TryGetContainer(podUid, containerId, out var container)
               && container.Contains(uid)
               && _containerSystem.Remove(uid, container);
    }
}
