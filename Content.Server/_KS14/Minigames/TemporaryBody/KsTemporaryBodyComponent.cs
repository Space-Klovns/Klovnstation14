namespace Content.Server._KS14.Minigames.TemporaryBody;

/// <summary>
///     A body lent to a player's mind by <see cref="KsTemporaryBodySystem"/>. Stays after the release when the body
///         does (a corpse left for the rest of a match), so ghost respawning keeps ignoring it.
/// </summary>
[RegisterComponent, Access(typeof(KsTemporaryBodySystem))]
public sealed partial class KsTemporaryBodyComponent : Component
{
    /// <summary>
    ///     The mind visiting this body; null once it has been released.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? Mind;
}
