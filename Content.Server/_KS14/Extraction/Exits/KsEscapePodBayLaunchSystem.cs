using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.SupplyPod;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Collections;
using Robust.Shared.Containers;

namespace Content.Server._KS14.Extraction.Exits;

/// <summary>
///     An escape pod bay's ride out: the contractor it accepts boards a pod on the bay's tile, the pod climbs away, and
///         the extraction finishes at the top of the climb, the Pobeg picking the pod up outside. A passenger that died
///         on the way, or whose pod was deleted under it, is set down on the bay instead; one aboard when the purge
///         starts is taken out at once.
/// </summary>
public sealed partial class KsEscapePodBayLaunchSystem : EntitySystem
{
    [Dependency] private SupplyPodSystem _supplyPodSystem = default!;
    [Dependency] private KsExtractionPointSystem _extractionPointSystem = default!;
    [Dependency] private KsRaidTravelSystem _travelSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;

    /// <summary>
    ///     A bay with no pod leaves the extraction to happen at once.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnExtractionPointDepart(Entity<KsEscapePodBayComponent> entity, ref KsExtractionPointDepartEvent args)
    {
        if (args.Handled || entity.Comp.PodPrototype is not { } podPrototype)
            return;

        var podUid = _supplyPodSystem.SpawnUnlaunchedPod(podPrototype, Transform(entity).Coordinates);
        if (!TryBoard(podUid, args.MobUid) || !_supplyPodSystem.TryLaunchPod(podUid, departs: true))
        {
            Log.Error($"{ToPrettyString(entity)} could not send {ToPrettyString(args.MobUid)} off in {ToPrettyString(podUid)}; extracting at once.");
            SetDown(podUid, args.MobUid);

            Del(podUid);
            return;
        }

        var boardingComponent = AddComp<KsEscapePodBoardingComponent>(podUid);
        boardingComponent.PassengerUid = args.MobUid;
        boardingComponent.BayUid = entity.Owner;
        args.Handled = true;
    }

    private bool TryBoard(EntityUid podUid, EntityUid passengerUid)
    {
        var container = _containerSystem.EnsureContainer<ContainerSlot>(podUid, KsEscapePodBoardingComponent.ContainerId);
        return _travelSystem.TryLetGo(passengerUid) && _containerSystem.Insert(passengerUid, container);
    }

    [SubscribeLocalEvent]
    private void OnDeparted(Entity<KsEscapePodBoardingComponent> entity, ref KsSupplyPodDepartedEvent args)
    {
        Finish(entity);
    }

    /// <summary>
    ///     The contractor boarded while the raid was open; the rest of the climb is only the sight of it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRaidEnding(ref KsRaidEndingEvent args)
    {
        // Gathered first: finishing removes the component being enumerated.
        var pods = new ValueList<Entity<KsEscapePodBoardingComponent>>();
        var query = EntityQueryEnumerator<KsEscapePodBoardingComponent, TransformComponent>();
        while (query.MoveNext(out var podUid, out var boardingComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == args.RaidMapUid)
                pods.Add((podUid, boardingComponent));
        }

        foreach (var pod in pods)
        {
            Finish(pod);
        }
    }

    /// <summary>
    ///     A pod deleted mid-climb sets its passenger down rather than take it along. Not on <c>ComponentShutdown</c>: a
    ///         deleted entity's children, contained ones included, are deleted before its components shut down. Not when
    ///         the whole map goes: the raid's teardown has killed and ghosted every body on it already.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnTerminating(Entity<KsEscapePodBoardingComponent> entity, ref EntityTerminatingEvent args)
    {
        if (Transform(entity).MapUid is { } mapUid && TerminatingOrDeleted(mapUid))
            return;

        var passengerUid = entity.Comp.PassengerUid;
        RemComp(entity.Owner, entity.Comp);
        SetDown(entity.Owner, passengerUid);
    }

    /// <summary>
    ///     Takes a living passenger out of the raid, or sets down one that can't be. Once: the boarding is over after.
    /// </summary>
    private void Finish(Entity<KsEscapePodBoardingComponent> pod)
    {
        var passengerUid = pod.Comp.PassengerUid;
        var bayUid = pod.Comp.BayUid;
        RemComp(pod.Owner, pod.Comp);

        if (!SetDown(pod.Owner, passengerUid))
            return;

        // Alive or critical, as a contractor counts as present; a body stays in the raid with what it carried.
        if (_mobStateSystem.IsDead(passengerUid))
            return;

        if (!_extractionPointSystem.TryCompleteExtraction(passengerUid, bayUid))
            Log.Warning($"{ToPrettyString(passengerUid)} could not be extracted from {ToPrettyString(pod.Owner)}, and is left on its bay.");
    }

    /// <summary>
    ///     Takes the passenger out of the pod, onto the tile the pod stands on (on the server, the bay's for the whole
    ///         climb). False if it is no longer aboard: gibbed, deleted, or taken out by other means.
    /// </summary>
    private bool SetDown(EntityUid podUid, EntityUid passengerUid)
    {
        return !TerminatingOrDeleted(passengerUid)
               && _containerSystem.TryGetContainer(podUid, KsEscapePodBoardingComponent.ContainerId, out var container)
               && container.Contains(passengerUid)
               && _containerSystem.Remove(passengerUid, container);
    }
}
