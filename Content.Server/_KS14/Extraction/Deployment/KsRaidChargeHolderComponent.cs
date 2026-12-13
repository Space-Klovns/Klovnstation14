namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     On someone holding on to raid fixtures, naming them, so that the shimmer is let go of when the holder is
///         deleted mid-hold and no end of the charge is ever raised (<see cref="KsRaidChargeShimmerSystem"/>).
/// </summary>
[RegisterComponent]
public sealed partial class KsRaidChargeHolderComponent : Component
{
    [ViewVariables]
    public HashSet<EntityUid> Fixtures = new();
}
