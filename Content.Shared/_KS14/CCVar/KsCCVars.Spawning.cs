using Robust.Shared.Configuration;

namespace Content.Shared._KS14.CCVar;

public sealed partial class KsCCVars
{
    /// <summary>
    ///     Makes every player spawn as if their character's spawn priority were this: <c>arrivals</c>,
    ///         <c>cryosleep</c> or <c>none</c> (case doesn't matter). Empty leaves each character's own choice alone.
    ///         Only the spawn itself is affected: the characters, and what is saved of them, are not changed.
    /// </summary>
    public static readonly CVarDef<string> ForcedSpawnPriority =
        CVarDef.Create("klovn.spawn.forced_priority", string.Empty, CVar.SERVERONLY);
}
