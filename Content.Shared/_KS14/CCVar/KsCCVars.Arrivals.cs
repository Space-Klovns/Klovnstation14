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
    ///         holding map. Latejoiners can board it while it is docked, and boarding it can extend this
    ///         (see <see cref="ArrivalsOnDemandBoardingTime"/>).
    /// </summary>
    public static readonly CVarDef<float> ArrivalsOnDemandDockTime =
        CVarDef.Create("klovn.arrivals.on_demand_dock_time", 30f, CVar.SERVERONLY);

    /// <summary>
    ///     Whenever a latejoiner boards a docked on-demand arrivals shuttle, it waits at least this many seconds more,
    ///         so they have time to get off. It never shortens the wait the shuttle already had.
    /// </summary>
    public static readonly CVarDef<float> ArrivalsOnDemandBoardingTime =
        CVarDef.Create("klovn.arrivals.on_demand_boarding_time", 20f, CVar.SERVERONLY);

    /// <summary>
    ///     The longest, in seconds from landing, that latejoiners can keep an on-demand arrivals shuttle docked. Without
    ///         a cap, a steady trickle of latejoiners would hold it at the station for good. Never less than the
    ///         dock time itself.
    /// </summary>
    public static readonly CVarDef<float> ArrivalsOnDemandMaxDockTime =
        CVarDef.Create("klovn.arrivals.on_demand_max_dock_time", 60f, CVar.SERVERONLY);
}
