namespace Content.Server._KS14.Extraction.Exits;

/// <summary>
///     An escape pod climbing away from its bay with a contractor aboard, whose extraction finishes at the top of the
///         climb. Removed the moment the boarding is finished, by whichever way comes first.
/// </summary>
[RegisterComponent, Access(typeof(KsEscapePodBayLaunchSystem))]
public sealed partial class KsEscapePodBoardingComponent : Component
{
    /// <summary>
    ///     The pod's slot for its passenger: one, so nothing can be stashed beside it, and with nothing to open it from
    ///         either side.
    /// </summary>
    public const string ContainerId = "ks_escape_pod_passenger";

    /// <summary>
    ///     Who boarded.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid PassengerUid;

    /// <summary>
    ///     The bay it launched from, told of the use when the extraction finishes.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid BayUid;
}
