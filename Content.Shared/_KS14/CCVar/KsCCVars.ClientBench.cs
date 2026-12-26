using Robust.Shared.Configuration;

namespace Content.Shared._KS14.CCVar;

public sealed partial class KsCCVars
{
    /// <summary>
    ///     Runs the scripted client benchmark as soon as the player is in game, then closes the client. Only meant for
    ///         a throwaway client on a local server, where the player is an admin.
    /// </summary>
    public static readonly CVarDef<bool> ClientBenchEnabled =
        CVarDef.Create("klovn.client_bench.enabled", false, CVar.CLIENTONLY);

    /// <summary>
    ///     Comma-separated entity prototype ids. The benchmark is run once beside the first entity of each.
    /// </summary>
    public static readonly CVarDef<string> ClientBenchScenes =
        CVarDef.Create("klovn.client_bench.scenes", "BoozeDispenser,Autolathe", CVar.CLIENTONLY);

    /// <summary>
    ///     How many mobs wander around the player in each scene.
    /// </summary>
    public static readonly CVarDef<int> ClientBenchMobs =
        CVarDef.Create("klovn.client_bench.mobs", 24, CVar.CLIENTONLY);

    /// <summary>
    ///     Seconds each measurement lasts.
    /// </summary>
    public static readonly CVarDef<float> ClientBenchPhaseSeconds =
        CVarDef.Create("klovn.client_bench.phase_seconds", 20f, CVar.CLIENTONLY);

    /// <summary>
    ///     Seconds spent walking about in the first scene before measuring, so that hot code is fully compiled.
    /// </summary>
    public static readonly CVarDef<float> ClientBenchWarmupSeconds =
        CVarDef.Create("klovn.client_bench.warmup_seconds", 60f, CVar.CLIENTONLY);

    /// <summary>
    ///     Seconds each scene keeps running unmeasured at its end, for an outside profiler to sample. 0 for none.
    /// </summary>
    public static readonly CVarDef<float> ClientBenchTraceSeconds =
        CVarDef.Create("klovn.client_bench.trace_seconds", 0f, CVar.CLIENTONLY);
}
