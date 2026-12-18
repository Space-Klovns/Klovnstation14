using Robust.Shared.Timing;

namespace Content.Client._KS14.Gathering;

/// <summary>
///     Client-only marker on a networked rock that this client's kept projectile gathered: the rock is detached as a
///         predicted deletion until the server deletes it, or until <see cref="ExpiryTime"/> lets the server's state
///         restore it if the gather was refused.
/// </summary>
[RegisterComponent, Access(typeof(KsPredictedGatheredSystem))]
public sealed partial class KsPredictedGatheredComponent : Component
{
    [ViewVariables]
    public TimeSpan ExpiryTime;
}
