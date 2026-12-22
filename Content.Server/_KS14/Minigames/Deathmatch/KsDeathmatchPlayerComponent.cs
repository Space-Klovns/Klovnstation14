using Robust.Shared.Network;

namespace Content.Server._KS14.Minigames.Deathmatch;

/// <summary>On a player's clone: which match and which player it belongs to.</summary>
[RegisterComponent]
[Access(typeof(KsDeathmatchSystem), typeof(KsDeathmatchEliminationSystem))]
public sealed partial class KsDeathmatchPlayerComponent : Component
{
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public EntityUid Lobby;

    [ViewVariables(VVAccess.ReadOnly)]
    public NetUserId User;
}
