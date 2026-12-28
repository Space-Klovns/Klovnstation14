using Content.Shared.Administration;
using Content.Shared.CCVar.CVarAccess;
using Robust.Shared.Configuration;

namespace Content.Shared._KS14.CCVar;

public sealed partial class KsCCVars
{
    /// <summary>
    ///     The part of the server's time that the scripts of all packet executors together may take in the long run.
    ///         Past it, they wait longer, and signals and buttons are ignored. Each executor has a smaller share of
    ///         its own.
    /// </summary>
    [CVarControl(AdminFlags.Server)]
    public static readonly CVarDef<float> PacketScriptTimeShare =
        CVarDef.Create("klovn.packets.script_time_share", 0.2f, CVar.SERVERONLY);

    /// <summary>
    ///     After how many seconds of scripts in one tick no more waiting packet scripts are continued. The rest come
    ///         first in the next tick.
    /// </summary>
    [CVarControl(AdminFlags.Server)]
    public static readonly CVarDef<float> PacketScriptTickBudget =
        CVarDef.Create("klovn.packets.script_tick_budget", 0.05f, CVar.SERVERONLY);
}
