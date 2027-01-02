namespace Content.Client._KS14.Hallucinations;

/// <summary>
///     On everything this client spawned for itself as a hallucination, sounds included. It is deleted once the
///         player is no longer on the map it was made for.
/// </summary>
[RegisterComponent, Access(typeof(KsPrivateHallucinationSystem))]
public sealed partial class KsPrivateHallucinationComponent : Component
{
    /// <summary>
    ///     The map the player was on. Not the entity's own: a sound without a position is on none.
    /// </summary>
    [ViewVariables]
    public EntityUid? MapUid;
}
