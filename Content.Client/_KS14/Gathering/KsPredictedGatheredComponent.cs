using Robust.Shared.Timing;

namespace Content.Client._KS14.Gathering;

/// <summary>
///     Client-only marker on a networked rock that this client's kept projectile gathered: its sprites are hidden and
///         its local collision disabled until the server deletes the rock, or until <see cref="ExpiryTime"/> restores it
///         if the server refused.
/// </summary>
[RegisterComponent, Access(typeof(KsPredictedGatheredSystem))]
public sealed partial class KsPredictedGatheredComponent : Component
{
    [ViewVariables]
    public TimeSpan ExpiryTime;

    [ViewVariables]
    public bool SpriteWasVisible;

    [ViewVariables]
    public bool CollisionWasEnabled;
}
