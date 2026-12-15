using Content.Shared.Administration;
using Content.Shared.CCVar.CVarAccess;
using Robust.Shared.Configuration;

namespace Content.Shared._KS14.CCVar;

public sealed partial class KsCCVars
{
    /// <summary>
    ///     Seed for the round's planet. 0 picks a new one every round.
    /// </summary>
    [CVarControl(AdminFlags.Mapping)]
    public static readonly CVarDef<int> PlanetSeed =
        CVarDef.Create("klovn.planet.seed", 0, CVar.SERVERONLY);

    /// <summary>
    ///     Milliseconds per tick all planets together may spend streaming chunks in and out. At least one chunk is
    ///         always loaded a tick, so a planet never stalls.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> PlanetStreamBudget =
        CVarDef.Create("klovn.planet.stream_budget_ms", 2f, CVar.SERVERONLY);

    /// <summary>
    ///     Seconds a chunk stays loaded after the last loader leaves it, so that walking back and forth across a chunk
    ///         edge doesn't reload it.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> PlanetUnloadDelay =
        CVarDef.Create("klovn.planet.unload_delay", 10f, CVar.SERVERONLY);

    /// <summary>
    ///     Radius in tiles around the grids of a planet that is streamed in before the round starts.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<int> PlanetStartArea =
        CVarDef.Create("klovn.planet.start_area", 64, CVar.SERVERONLY);

    /// <summary>
    ///     Planet regions generated at once, each on a worker thread, nearest the players first. The rest wait their turn.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<int> PlanetMaxJobs =
        CVarDef.Create("klovn.planet.max_concurrent_jobs", 2, CVar.SERVERONLY);

    /// <summary>
    ///     A planet to put every game map on that names none of its own (<c>ksPlanet</c>): for trying maps on a planet,
    ///         and for dev starts straight onto one. Empty does nothing.
    /// </summary>
    [CVarControl(AdminFlags.Mapping)]
    public static readonly CVarDef<string> PlanetForce =
        CVarDef.Create("klovn.planet.force", string.Empty, CVar.SERVERONLY);

    /// <summary>
    ///     Seconds a planet region nobody is near is kept before it is dropped. It is rebuilt exactly if it is wanted again,
    ///         so this only trades memory against generating it twice.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> PlanetRegionTtl =
        CVarDef.Create("klovn.planet.region_ttl", 300f, CVar.SERVERONLY);
}
