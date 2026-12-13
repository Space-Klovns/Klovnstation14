namespace Content.Server._KS14.Extraction.Exits;

/// <summary>
///     A pod climbing away from an extraction point with a contractor aboard, and the point's cargo if it sent any, whose
///         extraction finishes at the top of the climb. Removed the moment the ride is finished, by whichever way comes
///         first.
/// </summary>
[RegisterComponent, UnsavedComponent, Access(typeof(KsExtractionPodRideSystem))]
public sealed partial class KsExtractionPodRideComponent : Component
{
    /// <summary>
    ///     The pod's slot for its passenger: one, so nothing can be stashed beside it, and with nothing to open it from
    ///         either side.
    /// </summary>
    public const string PassengerContainerId = "ks_extraction_pod_passenger";

    /// <summary>
    ///     The pod's slot for the point's cargo, likewise closed to everyone.
    /// </summary>
    public const string CargoContainerId = "ks_extraction_pod_cargo";

    /// <summary>
    ///     Who boarded.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid PassengerUid;

    /// <summary>
    ///     The point it launched from, told of the use when the extraction finishes.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid PointUid;

    /// <summary>
    ///     What the point sent along, if anything.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? CargoUid;
}
