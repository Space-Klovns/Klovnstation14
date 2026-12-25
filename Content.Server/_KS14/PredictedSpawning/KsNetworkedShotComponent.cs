namespace Content.Server._KS14.PredictedSpawning;

/// <summary>
///     On a projectile that existed before it was shot (an arrow, a syringe), last shot by a player's own request: that
///         player's client shot the networked entity too, and plays its hit itself.
/// </summary>
[RegisterComponent, UnsavedComponent, Access(typeof(KsPredictedSpawnSystem))]
public sealed partial class KsNetworkedShotComponent : Component
{
    [ViewVariables]
    public EntityUid PredictingUser;
}
