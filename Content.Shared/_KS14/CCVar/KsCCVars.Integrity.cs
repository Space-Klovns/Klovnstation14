using Content.Shared.Administration;
using Content.Shared.CCVar.CVarAccess;
using Robust.Shared.Configuration;

namespace Content.Shared._KS14.CCVar;

public sealed partial class KsCCVars
{
    /// <summary>
    ///     Whether clients check themselves for tampering and report to the server. While off, the server sends no
    ///         challenge, and clients run no probe and send nothing. Keep it off on any server that development
    ///         clients join: they load assemblies an installed client never does.
    /// </summary>
    [CVarControl(AdminFlags.Host)]
    public static readonly CVarDef<bool> IntegrityEnabled =
        CVarDef.Create("klovn.integrity.enabled", false, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    ///     Seconds between two challenges to one client, before jitter.
    /// </summary>
    [CVarControl(AdminFlags.Host)]
    public static readonly CVarDef<float> IntegrityChallengeInterval =
        CVarDef.Create("klovn.integrity.challenge_interval", 300f, CVar.SERVERONLY);

    /// <summary>
    ///     Seconds a client has to answer a challenge before the server logs it as unanswered.
    /// </summary>
    [CVarControl(AdminFlags.Host)]
    public static readonly CVarDef<float> IntegrityResponseTimeout =
        CVarDef.Create("klovn.integrity.response_timeout", 30f, CVar.SERVERONLY);

    /// <summary>
    ///     How many times slower a reflection getter may be deep in the stack than near its top before the client
    ///         reports it as suspicious. Zero means the timing probe only ever reports its measurements.
    /// </summary>
    [CVarControl(AdminFlags.Host)]
    public static readonly CVarDef<float> IntegrityLatencyRatio =
        CVarDef.Create("klovn.integrity.latency_ratio", 0f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    ///     Nanoseconds per call the deep measurement must also exceed, so that noise around a getter costing a few
    ///         nanoseconds cannot cross <see cref="IntegrityLatencyRatio"/> alone.
    /// </summary>
    [CVarControl(AdminFlags.Host)]
    public static readonly CVarDef<float> IntegrityLatencyFloorNs =
        CVarDef.Create("klovn.integrity.latency_floor_ns", 0f, CVar.SERVER | CVar.REPLICATED);
}
