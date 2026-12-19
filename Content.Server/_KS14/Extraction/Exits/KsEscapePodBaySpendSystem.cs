using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Events;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Exits;

namespace Content.Server._KS14.Extraction.Exits;

/// <summary>
///     An escape pod bay is used once: when its pod has launched with someone aboard, the bay is spent
///         (<see cref="KsEscapePodBaySystem.Spend"/>) and is no longer a live extraction point.
/// </summary>
public sealed partial class KsEscapePodBaySpendSystem : EntitySystem
{
    [Dependency] private KsEscapePodBaySystem _escapePodBaySystem = default!;
    [Dependency] private KsExtractionPointSystem _extractionPointSystem = default!;

    /// <summary>
    ///     After the ride system, which handles the departure when the pod launched; unhandled, the mob was taken back
    ///         at once and no pod went.
    /// </summary>
    [SubscribeLocalEvent(after: [typeof(KsExtractionPodRideSystem)])]
    private void OnExtractionPointDepart(Entity<KsEscapePodBayComponent> entity, ref KsExtractionPointDepartEvent args)
    {
        if (!args.Handled || !entity.Comp.SingleUse)
            return;

        SpendBay(entity);
    }

    /// <summary>
    ///     The bay is spent at once: its cradle shows empty, it refuses everyone and is no live extraction point.
    /// </summary>
    public void SpendBay(Entity<KsEscapePodBayComponent> entity)
    {
        _escapePodBaySystem.Spend(entity);
        if (TryComp<KsExtractionPointComponent>(entity, out var pointComponent))
            _extractionPointSystem.Retire((entity.Owner, pointComponent));
    }
}
