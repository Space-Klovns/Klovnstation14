using Robust.Shared.Player;

namespace Content.Server._KS14.GhostRespawn;

/// <summary>
///     On the body a player's respawn timer is tracked by, their 'original body': reviving it cancels the timer.
/// </summary>
[RegisterComponent, Access(typeof(GhostRespawnSystem))]
public sealed partial class KsGhostRespawnBodyComponent : Component
{
    [ViewVariables]
    public ICommonSession? Session;
}
