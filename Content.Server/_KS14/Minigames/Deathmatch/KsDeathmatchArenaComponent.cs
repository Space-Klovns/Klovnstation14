namespace Content.Server._KS14.Minigames.Deathmatch;

/// <summary>On a match's arena map: the lobby it belongs to.</summary>
[RegisterComponent]
[Access(typeof(KsDeathmatchSystem), typeof(KsDeathmatchArenaSystem))]
public sealed partial class KsDeathmatchArenaComponent : Component
{
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public EntityUid Lobby;
}
