using Robust.Shared.Configuration;

namespace Content.Shared._KS14.CCVar;

public sealed partial class KsCCVars
{
    /// <summary>
    ///     Arrivals without a terminal: the arrivals shuttle idles on an empty holding map, and flies to the station
    ///         the moment a latejoiner spawns aboard it. Off: the older terminal-and-shuttle-loop arrivals. Read when
    ///         arrivals are set up, so a change applies from the next round (or from toggling <c>shuttle.arrivals</c>).
    /// </summary>
    public static readonly CVarDef<bool> ArrivalsOnDemand =
        CVarDef.Create("klovn.arrivals.on_demand", true, CVar.SERVERONLY);

    /// <summary>
    ///     How long, in seconds, an on-demand arrivals shuttle stays docked at the station before returning to its
    ///         holding map. Latejoiners can still board it until shortly before it leaves.
    /// </summary>
    public static readonly CVarDef<float> ArrivalsOnDemandDockTime =
        CVarDef.Create("klovn.arrivals.on_demand_dock_time", 30f, CVar.SERVERONLY);
}
