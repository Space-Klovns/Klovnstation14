namespace Content.Server._KS14.SupplyPod;

/// <summary>
///     Raised on a pod launched to depart (<see cref="SupplyPodSystem.TryLaunchPod"/>) at the top of its climb, just
///         before it is queued for deletion: the last moment to take anything out of it.
/// </summary>
[ByRefEvent]
public readonly record struct KsSupplyPodDepartedEvent;
