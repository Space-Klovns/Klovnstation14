using Content.Shared.Administration;
using Content.Shared.CCVar.CVarAccess;
using Robust.Shared.Configuration;

namespace Content.Shared._KS14.CCVar;

public sealed partial class KsCCVars
{
    /// <summary>Whether ghosts can open minigame lobbies. Replicated so the ghost HUD can hide its button.</summary>
    [CVarControl(AdminFlags.Server)]
    public static readonly CVarDef<bool> MinigamesEnabled =
        CVarDef.Create("klovn.minigames.enabled", true, CVar.ARCHIVE | CVar.REPLICATED | CVar.SERVER);

    /// <summary>The most lobbies that may be open at once.</summary>
    [CVarControl(AdminFlags.Server)]
    public static readonly CVarDef<int> MinigamesMaxLobbies =
        CVarDef.Create("klovn.minigames.max_lobbies", 4, CVar.SERVERONLY);
}
