using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.SupplyPod;
using Content.Shared._KS14.Extraction.Exits;

namespace Content.Server._KS14.Extraction.Exits;

/// <summary>
///     What everyone near an escape pod bay sees as it extracts someone: a pod lifting off from the bay and leaving for
///         good, the Pobeg picking it up outside. The extraction itself is done by then, at launch; the pod is the
///         sight of it.
/// </summary>
public sealed partial class KsEscapePodBayLaunchSystem : EntitySystem
{
    [Dependency] private SupplyPodSystem _supplyPodSystem = default!;

    [SubscribeLocalEvent]
    private void OnExtractionPointUsed(Entity<KsEscapePodBayComponent> entity, ref KsExtractionPointUsedEvent args)
    {
        if (entity.Comp.PodPrototype is not { } podPrototype)
            return;

        var podUid = _supplyPodSystem.SpawnUnlaunchedPod(podPrototype, Transform(entity).Coordinates);
        if (!_supplyPodSystem.TryLaunchPod(podUid, departs: true))
        {
            Log.Error($"{ToPrettyString(entity)} could not launch its pod {ToPrettyString(podUid)}.");
            Del(podUid);
        }
    }
}
