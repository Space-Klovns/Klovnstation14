using Robust.Shared.Map;

namespace Content.Server._KS14.Minigames.TemporaryBody;

/// <summary>
///     A ghost kept in nullspace while its player is in a temporary body, so nobody can see, follow or touch it. Its
///         player leaving it doesn't delete it (<c>GhostSystem.OnPlayerDetached</c>).
/// </summary>
[RegisterComponent, Access(typeof(KsTemporaryBodySystem))]
public sealed partial class KsParkedGhostComponent : Component
{
    /// <summary>
    ///     Where the ghost was, to put it back.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public EntityCoordinates SavedCoordinates;
}
