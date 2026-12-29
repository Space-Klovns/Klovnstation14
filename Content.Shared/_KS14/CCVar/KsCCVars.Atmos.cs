using Content.Shared.Administration;
using Content.Shared.CCVar.CVarAccess;
using Robust.Shared.Configuration;

namespace Content.Shared._KS14.CCVar;

public sealed partial class KsCCVars
{
    /// <summary>
    ///     Whether gas crossing a grid's boundary pushes that grid, as it would a rocket.
    ///     Covers both air venting into space and air blowing in from a map that has an atmosphere.
    /// </summary>
    [CVarControl(AdminFlags.Fun)]
    public static readonly CVarDef<bool> AtmosSpacingThrust =
        CVarDef.Create("klovn.atmos.spacing_thrust", true, CVar.SERVERONLY);

    /// <summary>
    ///     Scales the impulse produced by <see cref="AtmosSpacingThrust"/>.
    /// </summary>
    /// <remarks>
    ///     <para>1 is the impulse the gas actually carries away, but a grid's physics mass is nothing like the mass
    ///         of the station it is drawn as: grid chunk fixtures use <c>SharedShuttleSystem.TileDensityMultiplier</c>,
    ///         so a tile of hull weighs 0.5 kg to the physics engine, against the 800 kg
    ///         <c>ContentTileDefinition.Mass</c> gives it for shuttle impacts. A tile of room air weighs 3 kg. At 1,
    ///         venting one tile of air moves a 5000-tile station at 0.56 m/s and venting a room reaches 11 m/s.</para>
    ///
    ///     <para>Scaling by 1/1600 would put the impulse back in proportion to that 800 kg/tile figure, which is the
    ///         honest answer - and an invisible one, since a realistic station shrugs a breach off. The default is
    ///         16x that instead, enough that a serious breach visibly shoves the station over a few seconds while a
    ///         small leak still does nothing.</para>
    /// </remarks>
    [CVarControl(AdminFlags.Fun)]
    public static readonly CVarDef<float> AtmosSpacingThrustMultiplier =
        CVarDef.Create("klovn.atmos.spacing_thrust_multiplier", 0.008f, CVar.SERVERONLY);

    /// <summary>
    ///     How long, in seconds, a grid takes to be handed the impulse it is owed - the time constant of the
    ///     reservoir drain, so 63% arrives within one of these and 95% within three.
    ///     Momentum is conserved regardless of this value; it only decides how abrupt the shove feels.
    ///     Zero or less applies each impulse the moment it is worked out, which reads as a jolt.
    /// </summary>
    [CVarControl(AdminFlags.Fun)]
    public static readonly CVarDef<float> AtmosSpacingThrustSmoothing =
        CVarDef.Create("klovn.atmos.spacing_thrust_smoothing", 0.5f, CVar.SERVERONLY);

    /// <summary>
    ///     How often, in seconds, something touching a puddle is asked whether it is hot, and so heats the puddle. The
    ///         heat it puts in scales with the interval, so this sets how smoothly a puddle warms, not how fast.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> AtmosHotPuddleCheckInterval =
        CVarDef.Create("klovn.atmos.hot_puddle_check_interval", 0.08f, CVar.SERVERONLY);

    /// <summary>
    ///     How well an uncovered puddle, ice sheet or open container radiates heat to the air around it, or into vacuum,
    ///         from 0 (not at all) to 1 (a black body), over its radiating area. Radiation grows with the fourth power of
    ///         temperature, so this mostly decides how hot a burning puddle can get against the fire heating it. 0 turns
    ///         it off.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> AtmosPuddleEmissivity =
        CVarDef.Create("klovn.atmos.puddle_emissivity", 0.9f, CVar.SERVERONLY);

    /// <summary>
    ///     Units per second a puddle or ice sheet loses in vacuum, on top of whatever boils or sublimes off it: in thin
    ///         enough air, either cools itself by boiling until it stalls, and would otherwise sit in a spaced room for
    ///         ever. What goes is that reagent's gas on the tile when it has one, or simply gone. Vacuum is air thinner than
    ///         <see cref="AtmosPuddleVacuumPressure"/>, space included. Fast, so a spaced room is clear within
    ///         seconds rather than littered for minutes: a 30u pool lasts about 6 s. 0 turns it off.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> AtmosPuddleVacuumDissipationRate =
        CVarDef.Create("klovn.atmos.puddle_vacuum_dissipation_rate", 5f, CVar.SERVERONLY);

    /// <summary>
    ///     Units per second a puddle or ice sheet loses where a map's own air reaches it: on a planet's surface, or on a
    ///         grid tile open to the planet, such as a lattice or a grid with no atmosphere of its own. Weather and wind
    ///         dry it, whatever it is and however cold the planet. Air thinner than <see cref="AtmosPuddleVacuumPressure"/>
    ///         is vacuum instead. 0 turns it off.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> AtmosPuddleExposedDissipationRate =
        CVarDef.Create("klovn.atmos.puddle_exposed_dissipation_rate", 0.1f, CVar.SERVERONLY);

    /// <summary>
    ///     Pressure, in kPa, below which the air over a puddle or ice sheet counts as vacuum for
    ///         <see cref="AtmosPuddleVacuumDissipationRate"/>. Well below anything breathable, and above what a spaced
    ///         room is left with.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> AtmosPuddleVacuumPressure =
        CVarDef.Create("klovn.atmos.puddle_vacuum_pressure", 1f, CVar.SERVERONLY);

    /// <summary>
    ///     How often, in seconds, every puddle's tile effects run: catching fire, boiling, and the rest. Each run covers
    ///         the time since the last, so this sets how quickly a puddle reacts, not how fast anything happens. Every
    ///         puddle with tile effects is updated each time, so halving it doubles that work.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> AtmosPuddleTileEffectInterval =
        CVarDef.Create("klovn.atmos.puddle_tile_effect_interval", 0.25f, CVar.SERVERONLY);

    /// <summary>
    ///     How fast, in tiles per second, flame runs across a spill of something an open flame lights (welding fuel,
    ///         napalm), however cold it is. It moves in whole tiles once per puddle tile-effect update
    ///         (<see cref="AtmosPuddleTileEffectInterval"/>), carrying the fraction over, so the interval doesn't change
    ///         the speed. 0 turns it off, so a spill only catches as its tiles heat up.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> AtmosFlameSpreadRate =
        CVarDef.Create("klovn.atmos.flame_spread_rate", 6f, CVar.SERVERONLY);

    /// <summary>
    ///     Isentropic efficiency of atmos pumps, from 0 to 1: a pump compressing gas heats it by the ideal adiabatic rise
    ///         over this. Lower is hotter.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> AtmosPumpEfficiency =
        CVarDef.Create("klovn.atmos.pump_efficiency", 0.7f, CVar.SERVERONLY);

    /// <summary>
    ///     Share of a pump's compression heat that stays in the gas it moves, as if through an aftercooler; the rest goes
    ///         into the pump's tile air, so no heat is created or destroyed. 1 keeps it all in the gas. The balance knob
    ///         for pump heat: the default leaves pumped gas a little warm and the pump's room warmer.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> AtmosPumpCompressionHeatFraction =
        CVarDef.Create("klovn.atmos.pump_compression_heat_fraction", 0.1f, CVar.SERVERONLY);

    /// <summary>
    ///     Share of the compression heat a powered device doesn't keep in its gas that it turns back into electricity, from
    ///         0 to 1, rather than heating its room. The device isn't billed for what it recovers. The balance knob for how
    ///         hot a working pump's room gets. A device off the grid recovers nothing.
    /// </summary>
    /// <remarks>
    ///     The default breaks the second law on purpose: see <c>KsTransferThermoSystem.Apply</c>.
    /// </remarks>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> AtmosPumpHeatRecovery =
        CVarDef.Create("klovn.atmos.pump_heat_recovery", 0.95f, CVar.SERVERONLY);

    /// <summary>
    ///     Share of the compression heat a device with no power receiver at all, such as a filter or a mixer, doesn't keep in
    ///         its gas that it takes away rather than heating its room, from 0 to 1. Such a device can't be billed or
    ///         powered, so this stands in for <see cref="AtmosPumpHeatRecovery"/>; without it, a filter would heat its room
    ///         twenty times more than a pump doing the same work. A device that has a receiver but no power still recovers
    ///         nothing.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> AtmosUnpoweredHeatRecovery =
        CVarDef.Create("klovn.atmos.unpowered_heat_recovery", 0.95f, CVar.SERVERONLY);

    /// <summary>
    ///     How far past its idle load a compressing device's electrical load can climb, as a multiple of that idle load: at
    ///         4, a 200 W pump draws at most 1 kW. What is left of its work past that goes unpaid. Mind that this adds up:
    ///         an APC with many devices on it stops them climbing past what it can sustain.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> AtmosPumpMaxLoadMultiplier =
        CVarDef.Create("klovn.atmos.pump_max_load_multiplier", 4f, CVar.SERVERONLY);

    /// <summary>
    ///     Share of a cooking-off pipe net's explosive fluid its bursting pipes spray onto their tiles, from 0 to 1, as
    ///         liquid at the net's temperature. The rest goes into the explosions. 0 makes them pure blasts; 1 sprays
    ///         everything and explodes nothing.
    /// </summary>
    [CVarControl(AdminFlags.Fun)]
    public static readonly CVarDef<float> AtmosPipeCookOffSpillFraction =
        CVarDef.Create("klovn.atmos.pipe_cookoff_spill_fraction", 0.3f, CVar.SERVERONLY);

    /// <summary>
    ///     Whether reagent vapor in tile air spreads between tiles by itself. A kill switch: off, it stays where it is or
    ///         goes with the wind, and costs nothing.
    /// </summary>
    [CVarControl(AdminFlags.Server)]
    public static readonly CVarDef<bool> AtmosTileVapor =
        CVarDef.Create("klovn.atmos.vapor.enabled", true, CVar.SERVERONLY);

    /// <summary>
    ///     Least vapor, in moles, that spreads onto a tile without any of its reagent, and least difference between two tiles
    ///         that keeps them spreading. Higher makes clouds smaller and cheaper. Below the least moles a tile can hold, that is used.
    /// </summary>
    public static readonly CVarDef<float> AtmosTileVaporMinimumMoles =
        CVarDef.Create("klovn.atmos.vapor.minimum_moles", 0.001f, CVar.SERVERONLY);

    /// <summary>
    ///     Difference between two tiles' vapor, as a share of what both hold, under which they stop spreading. From 0 to 0.5.
    /// </summary>
    public static readonly CVarDef<float> AtmosTileVaporSettledRatio =
        CVarDef.Create("klovn.atmos.vapor.settled_ratio", 0.01f, CVar.SERVERONLY);

    /// <summary>
    ///     Seconds a trace of vapor in tile air, under the 0.01u a solution can hold, takes to fade. 0 or less keeps it.
    /// </summary>
    public static readonly CVarDef<float> AtmosTileVaporTraceSeconds =
        CVarDef.Create("klovn.atmos.vapor.trace_seconds", 60f, CVar.SERVERONLY);

    /// <summary>
    ///     Seconds between two times that vapor past saturation condenses out of a tile's air, up to 60. The rate stays the same:
    ///         longer means fewer, bigger drops, and puddles that change less often. 0 is every atmos cycle.
    /// </summary>
    public static readonly CVarDef<float> AtmosTileVaporCondenseInterval =
        CVarDef.Create("klovn.atmos.vapor.condense_interval", 3f, CVar.SERVERONLY);

    /// <summary>
    ///     Units past saturation a tile's vapor needs to start a puddle. Less stays in the air, or gathers where there is a puddle
    ///         already. Keeps a thin cloud from leaving a puddle nobody can see on every tile.
    /// </summary>
    public static readonly CVarDef<float> AtmosTileVaporCondenseMinimumUnits =
        CVarDef.Create("klovn.atmos.vapor.condense_minimum_units", 0.25f, CVar.SERVERONLY);

    /// <summary>
    ///     Most tiles of a grid whose air condenses into a puddle in one tick, linked gas included. Making puddles is slow. The
    ///         rest wait for the next ticks, and condense for the time they waited as well.
    /// </summary>
    public static readonly CVarDef<int> AtmosTileCondensationTilesPerTick =
        CVarDef.Create("klovn.atmos.condense_tiles_per_tick", 20, CVar.SERVERONLY);

    /// <summary>
    ///     How many times its own volume of air a breath draws vapor from, when breathing the air around one and not a tank.
    ///         A breath is a 5000th of a tile, so without this fumes would do next to nothing. At the default a breath, every
    ///         4 seconds, takes 70% of the tile's vapor: 17.5% a second, where smoke gives 10%. What is breathed in leaves the air.
    /// </summary>
    [CVarControl(AdminFlags.Server, min: 0f, max: 100000f)]
    public static readonly CVarDef<float> AtmosVaporBreathMultiplier =
        CVarDef.Create("klovn.atmos.vapor.breath_multiplier", 3500f, CVar.SERVERONLY);

    /// <summary>
    ///     The most the haze of vapor in tile air hides of what is behind it, from 0, never drawn, to 0.8. The
    ///         server sets it for everyone, and each client applies it as it draws.
    /// </summary>
    [CVarControl(AdminFlags.Server, min: 0f, max: 0.8f)]
    public static readonly CVarDef<float> AtmosVaporHazeMaximumOpacity =
        CVarDef.Create("klovn.atmos.vapor.haze_maximum_opacity", 0.7f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    ///     Units of vapor on a tile up to which there is no haze to see. Any more shows as the faintest there is, which stays
    ///         until a quarter of this is gone again.
    /// </summary>
    public static readonly CVarDef<float> AtmosVaporHazeMinimumUnits =
        CVarDef.Create("klovn.atmos.vapor.haze_minimum_units", 0.25f, CVar.SERVERONLY);

    /// <summary>
    ///     Units of vapor on a tile, over the minimum, that make half the thickest haze. Twice as many make three quarters
    ///         of it, and so on.
    /// </summary>
    [CVarControl(AdminFlags.Server, min: 0.01f, max: 1000f)]
    public static readonly CVarDef<float> AtmosVaporHazeHalfUnits =
        CVarDef.Create("klovn.atmos.vapor.haze_half_units", 3f, CVar.SERVERONLY);

    /// <summary>
    ///     Seconds between updates of the haze, up to 60, each sent only to players near what changed. Clients fade over the same time, within 0.1 to 2.
    /// </summary>
    public static readonly CVarDef<float> AtmosVaporHazeInterval =
        CVarDef.Create("klovn.atmos.vapor.haze_interval", 0.5f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    ///     How much denser and thinner the patches in thick haze are, as a share of it, up to 1. At 0 haze is even.
    /// </summary>
    public static readonly CVarDef<float> AtmosVaporHazeUnevenness =
        CVarDef.Create("klovn.atmos.vapor.haze_unevenness", 0.5f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    ///     Seconds until those patches, which drift, are all back where they started. More is slower, and at 0 they stay put.
    /// </summary>
    public static readonly CVarDef<float> AtmosVaporHazeDriftSeconds =
        CVarDef.Create("klovn.atmos.vapor.haze_drift_seconds", 180f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    ///     Whether visible gases are drawn like that haze, blended from tile to tile, instead of as a square on each. Fire
    ///         isn't, and neither is the air of a whole map. On trial.
    /// </summary>
    public static readonly CVarDef<bool> AtmosGasHaze =
        CVarDef.Create("klovn.atmos.gas_haze", true, CVar.CLIENTONLY);
}
