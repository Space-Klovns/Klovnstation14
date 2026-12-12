using Content.Shared._KS14.SupplyPod;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Exits;

/// <summary>
///     Whoever this extraction point accepts boards a pod on its tile, with whatever cargo the point hands over, and is
///         extracted at the top of the pod's climb, the Pobeg picking the pod up outside. Without it, a point extracts
///         at once. Only settings; the server's <c>KsExtractionPodRideSystem</c> runs the ride.
/// </summary>
[RegisterComponent]
public sealed partial class KsExtractionPodComponent : Component
{
    /// <summary>
    ///     The pod: spawned grounded on the point's tile with the passenger inside, launched, and gone at the top of its
    ///         climb.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId<SupplyPodComponent> PodPrototype;
}
