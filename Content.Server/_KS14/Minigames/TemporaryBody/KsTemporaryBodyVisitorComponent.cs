namespace Content.Server._KS14.Minigames.TemporaryBody;

/// <summary>
///     On a mind visiting a <see cref="KsTemporaryBodyComponent"/> body: what to give back when it is released.
/// </summary>
[RegisterComponent, Access(typeof(KsTemporaryBodySystem))]
public sealed partial class KsTemporaryBodyVisitorComponent : Component
{
    /// <summary>
    ///     The body being visited.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public EntityUid Body;

    /// <summary>
    ///     The ghost the player was in, parked (<see cref="KsParkedGhostComponent"/>) until the release.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public EntityUid Ghost;

    /// <summary>
    ///     Whether the ghost was the mind's visit (its owned entity a body it may return to) rather than its owned
    ///         entity.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public bool GhostWasVisiting;
}
