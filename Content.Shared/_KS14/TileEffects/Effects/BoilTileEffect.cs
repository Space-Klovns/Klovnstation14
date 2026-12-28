using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.EntitySystems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.TileEffects.Effects;

/// <summary>
///     Boils the reagent off a solution hotter than the reagent's boiling point at the tile's pressure, into the tile's
///         air as gas, or as vapor when it has no gas. Boiling takes <see cref="LatentHeat"/> out of the solution for every
///         unit, which is how water cools a hot puddle far more than its heat capacity alone would: it is the puddle-side
///         counterpart of the latent heat <c>ExtinguishTileReaction</c> takes out of the air.
/// </summary>
/// <remarks>
///     <para>
///         The energy is accounted the same way <c>ExtinguishTileReaction</c> accounts it: the boiled reagent's
///             sensible heat goes into the air along with its gas, and the latent heat leaves with the vapor. Never
///             cools the solution below the boiling point, and boils nothing when the tile has no air to take the gas.
///     </para>
///     <para>
///         The boiling point follows the tile's pressure along the reagent's Fluidmos vapor-pressure curve
///             (<see cref="KsPhaseMath.BoilingPointAt"/>): water in a spaced room boils away, cooling as it goes, and a
///             pressurised room raises the boiling point. At one atmosphere it is the reagent's own boiling point.
///     </para>
///     <para>
///         With <see cref="Sublimate"/>, a solution at or below the boiling point still boils, taking the latent heat
///             from the air instead, as dry ice does: so the reagent always ends up as gas, unless the air is colder
///             than it is.
///     </para>
///     <para>
///         With <see cref="Evaporate"/>, a solution below the boiling point evaporates into its tile as humidity, at the
///             Hertz–Knudsen rate towards saturation over the puddle's coverage of the tile, taking the latent heat from
///             the solution. A dry room dries a puddle; a humid or sealed one barely does.
///     </para>
/// </remarks>
public sealed partial class BoilTileEffect : KsTileEffect
{
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private SharedAtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private KsFluidmosPropertiesSystem _fluidmosPropertiesSystem = default!;
    [Dependency] private Content.Shared._KS14.Atmos.FoamBlanket.KsSharedFoamBlanketSystem _foamBlanketSystem = default!;

    /// <summary>
    ///     Energy, in joules, that boiling one unit takes out of the solution. Null takes the reagent's Fluidmos latent
    ///         heat (<see cref="KsPhaseMath.DefaultLatentHeat"/>), so pipes and puddles agree: for water that is its latent
    ///         heat in proportion to its specific heat (2260 J/g over 4.18 J/(g K)), scaled to a specific heat of
    ///         1 J/(u K), 540 J/u.
    /// </summary>
    [DataField]
    public float? LatentHeat;

    /// <summary>
    ///     Most units that may boil off per second; boiling is otherwise limited only by the heat available.
    /// </summary>
    [DataField]
    public float Rate = 10f;

    /// <summary>
    ///     The gas the reagent boils into. Null uses the gas whose reagent is this one, and boils nothing without one.
    /// </summary>
    [DataField]
    public Gas? Gas;

    /// <summary>
    ///     Moles of gas each unit becomes. Null is the reagent's Fluidmos moles per unit when it is linked to this gas,
    ///         and otherwise one mole per molar mass in units, treating a unit as a gram.
    /// </summary>
    /// <remarks>
    ///     A reagent given more than that should have its specific heat matched to it (moles per unit times the gas's
    ///         molar heat capacity), or its gas does not come out at the temperature it boiled at.
    /// </remarks>
    [DataField]
    public float? MolesPerUnit;

    /// <summary>
    ///     Whether the gas pushes the tile's other gases out into its neighbours, rather than raising the tile's pressure.
    /// </summary>
    [DataField]
    public bool Displace;

    /// <summary>
    ///     Whether the reagent still boils, at up to <see cref="Rate"/>, when the solution is not above its boiling
    ///         point, taking the latent heat from the tile's air. The air is never cooled below the boiling point.
    /// </summary>
    [DataField]
    public bool Sublimate;

    /// <summary>
    ///     Whether a solution below the boiling point evaporates into the tile's gas (see the remarks). For reagents with
    ///         a gas; the latent heat comes from the solution.
    /// </summary>
    [DataField]
    public bool Evaporate;

    /// <summary>
    ///     Whether the reagent boils into vapor in the tile's air instead of into a gas, for volatile reagents with none: a
    ///         hot puddle of fuel boils into fumes.
    /// </summary>
    [DataField]
    public bool Vapor;

    public override bool Execute(TileRef tileRef, float scale, ref KsTileEffectContext context)
    {
        if (!TryGetSubject(context, _prototypeManager, out var solution, out var reagent, out var reagentPrototype) ||
            reagentPrototype.BoilingPoint is not { } boilingPoint)
            return false;

        Gas? gas = null;
        if (!Vapor && (gas = GetGas(reagentPrototype)) == null)
            return false;

        var latentHeat = GetLatentHeat(reagentPrototype);
        if (latentHeat <= 0f)
            return false;

        var temperature = solution.Temperature;
        var specificHeat = reagentPrototype.SpecificHeat;
        if (!TryGetUnclaimed(context, _prototypeManager, solution, reagent, reagentPrototype, out var heatCapacity, out var available))
            return false;

        _fluidmosPropertiesSystem.TryGetProperties(reagentPrototype.ID, out var properties);
        var vaporizationEntropy = properties?.VaporizationEntropy ?? KsFluidmos.DefaultVaporizationEntropy;

        var air = GetTileAir(tileRef);
        var localBoilingPoint = air != null
            ? KsPhaseMath.BoilingPointAt(vaporizationEntropy, boilingPoint, air.Pressure)
            : boilingPoint;

        var molesPerUnit = gas is { } boiledGas ? GetMolesPerUnit(reagentPrototype, boiledGas) : 0f;
        var state = new BoilState(tileRef, solution, air, available, MathF.Min(available, Rate * scale), scale, molesPerUnit,
            heatCapacity, latentHeat, specificHeat, localBoilingPoint);

        var boiled = BoilInTurn(state, gas, reagent, properties, ref context.CarriedUnits);
        if (boiled <= 0f)
            return false;

        context.RemovedVolume += boiled;
        return true;
    }

    /// <summary>
    ///     Boils in turn on the solution's own heat, by evaporating, and on the air's heat, as far as each applies.
    /// </summary>
    /// <returns>The units that left the solution.</returns>
    private float BoilInTurn(in BoilState state, Gas? gas, ReagentId reagent, KsFluidReagentProperties? properties,
        ref float carriedUnits)
    {
        // On its own heat first, as far as that goes; the air only pays for sublimating, so this may boil into colder air.
        var boiled = state.Solution.Temperature > state.LocalBoilingPoint ? BoilOnOwnHeat(state, gas, reagent) : 0f;

        // Also above the boiling point, when the solution's excess heat is too little to boil off the least it can lose.
        if (Evaporate && boiled <= 0f && state.Seconds > 0f && gas is { } evaporatingGas && properties != null)
            boiled = EvaporateIntoAir(state, evaporatingGas, properties, ref carriedUnits);

        // Then whatever its own heat could not boil, with the latent heat from the air, which keeps the solution's
        //     temperature. A solution only just above its boiling point would otherwise stall there.
        if (Sublimate && gas is { } sublimatingGas && boiled < state.MaxUnits)
            boiled += SublimateFromAir(state, sublimatingGas, state.MaxUnits - boiled);

        return boiled;
    }

    /// <summary>
    ///     Boils what a solution above its boiling point can on its own heat, cooling it, into gas or vapor.
    /// </summary>
    /// <returns>The units that boiled.</returns>
    private float BoilOnOwnHeat(in BoilState state, Gas? gas, ReagentId reagent)
    {
        var temperature = state.Solution.Temperature;

        // Boiling b units leaves (C - b c)(T - T') = b L, so this much brings the solution down to exactly the boiling point.
        var excessTemperature = temperature - state.LocalBoilingPoint;
        var hotUnits = MathF.Min(state.MaxUnits,
            excessTemperature * state.HeatCapacity / (state.LatentHeat + excessTemperature * state.SpecificHeat));
        var boiled = gas is { } hotGas
            ? RaiseBoil(state.TileRef, hotGas, hotUnits, state.MolesPerUnit, state.SpecificHeat * temperature,
                latentEnergyPerUnitFromAir: 0f, Atmospherics.TCMB)
            : RaiseVapor(state.TileRef, reagent, hotUnits, state.LocalBoilingPoint);

        // Temperature is intensive, so removing the boiled units afterwards leaves this in place.
        if (boiled > 0f)
            state.Solution.Temperature = temperature - boiled * state.LatentHeat / (state.HeatCapacity - boiled * state.SpecificHeat);

        return boiled;
    }

    /// <summary>
    ///     Boils up to <paramref name="maxUnits"/> with the latent heat from the tile's air, as dry ice sublimes.
    /// </summary>
    /// <returns>The units that boiled.</returns>
    private float SublimateFromAir(in BoilState state, Gas gas, float maxUnits)
    {
        return RaiseBoil(state.TileRef, gas, maxUnits, state.MolesPerUnit, state.SpecificHeat * state.Solution.Temperature,
            latentEnergyPerUnitFromAir: state.LatentHeat, state.LocalBoilingPoint);
    }

    /// <summary>
    ///     Evaporates below the boiling point at the Hertz–Knudsen rate, towards saturation of the tile's air, over the
    ///         puddle's coverage of the tile, and cools the solution by the latent heat it pays.
    /// </summary>
    /// <remarks>
    ///     A solution loses no less than 0.01u at a time, which a small puddle takes many steps to evaporate, so what a
    ///         step falls short by is carried to the next. It is only a debt: until it adds up to 0.01u it stays in the
    ///         solution, takes no heat and adds no gas. It is dropped when evaporation stops.
    /// </remarks>
    /// <param name="carriedUnits">Units owed by earlier steps, updated to what is still owed after this one.</param>
    /// <returns>The units that evaporated.</returns>
    private float EvaporateIntoAir(in BoilState state, Gas gas, KsFluidReagentProperties properties, ref float carriedUnits)
    {
        var (tileRef, solution, air) = (state.TileRef, state.Solution, state.Air);
        var molesPerUnit = state.MolesPerUnit;

        var carriedBefore = carriedUnits;
        carriedUnits = 0f;

        // A sealed tile has no air to evaporate into, and a foam blanket seals the puddle in.
        if (air == null || air.Volume <= 0f || air.Temperature <= 0f || molesPerUnit <= 0f ||
            _foamBlanketSystem.TryGetBlanket(tileRef.GridUid, tileRef.GridIndices, out _))
            return 0f;

        var saturationPressure = KsPhaseMath.SaturationPressure(properties.VaporizationEntropy, properties.BoilingPoint, solution.Temperature);
        var partialPressure = air.GetMoles(gas) * Atmospherics.R * air.Temperature / air.Volume;
        if (saturationPressure <= partialPressure)
            return 0f;

        var coverage = MathF.Min(1f, (float)solution.Volume / KsFluidmos.PuddleReferenceVolume);
        var flux = KsPhaseMath.HertzKnudsenFlux(KsFluidmos.PuddleHertzKnudsenAlpha, saturationPressure - partialPressure,
            properties.InverseSqrtTwoPiMR, solution.Temperature);

        // Never past saturation of the tile's air.
        var gapMoles = (saturationPressure - partialPressure) * air.Volume / (Atmospherics.R * air.Temperature);
        var maxUnits = MathF.Min(gapMoles / molesPerUnit, state.Available);
        var units = MathF.Min(flux * coverage * state.Seconds / molesPerUnit, maxUnits);

        // The latent heat comes out of the solution, so no more goes than cools it to the air's dew point, where it would
        //     stop. Unbounded, a small puddle that is mostly this reagent could lose nearly all of it in one long step,
        //     leaving the divisor of its new temperature near zero and that temperature far below absolute zero.
        var dewPoint = KsPhaseMath.BoilingPointAt(properties.VaporizationEntropy, properties.BoilingPoint, partialPressure);
        var excessTemperature = solution.Temperature - dewPoint;
        if (excessTemperature <= 0f)
            return 0f;

        units = MathF.Min(units,
            excessTemperature * state.HeatCapacity / (state.LatentHeat + excessTemperature * state.SpecificHeat));

        // Air no warmer than the dew point has no heat to give for what was carried.
        var owedUnits = air.Temperature > dewPoint ? MathF.Min(carriedBefore + units, maxUnits) : units;
        return SpendOwedUnits(state, gas, properties.SpecificHeat, units, owedUnits, dewPoint, ref carriedUnits);
    }

    /// <summary>
    ///     Evaporates what a solution can lose of <paramref name="owedUnits"/>, and carries the rest.
    /// </summary>
    /// <remarks>
    ///     The solution pays the latent heat of what this step evaporates, as far as its dew point, and the air pays for
    ///         what was carried: it would have warmed the puddle back up over the steps that took. A puddle this small
    ///         could not pay for 0.01u at once without freezing, and has nothing left to pay for its last with.
    /// </remarks>
    /// <param name="stepUnits">Units this step evaporates, no more than the solution's own heat can pay for.</param>
    /// <param name="owedUnits">Those and the units carried from earlier steps.</param>
    /// <returns>The units that evaporated.</returns>
    private float SpendOwedUnits(
        in BoilState state,
        Gas gas,
        float gasSpecificHeat,
        float stepUnits,
        float owedUnits,
        float dewPoint,
        ref float carriedUnits)
    {
        var solution = state.Solution;
        var spentUnits = (float)FixedPoint2.New(owedUnits);
        if (spentUnits <= 0f)
        {
            carriedUnits = owedUnits;
            return 0f;
        }

        var latentHeatFromSolution = state.LatentHeat;
        if (spentUnits > stepUnits)
        {
            var spareEnergy = MathF.Max(state.HeatCapacity - spentUnits * state.SpecificHeat, 0f) * (solution.Temperature - dewPoint);
            latentHeatFromSolution = MathF.Min(stepUnits * state.LatentHeat, spareEnergy) / spentUnits;
        }

        var evaporated = RaiseBoil(state.TileRef, gas, spentUnits, state.MolesPerUnit, gasSpecificHeat * solution.Temperature,
            latentEnergyPerUnitFromAir: state.LatentHeat - latentHeatFromSolution, dewPoint);

        // What the air could not pay for is not owed.
        if (evaporated >= spentUnits)
            carriedUnits = MathF.Max(owedUnits - spentUnits, 0f);

        // Temperature is intensive, so removing the evaporated units afterwards leaves this in place.
        if (evaporated > 0f && latentHeatFromSolution > 0f)
            solution.Temperature -= evaporated * latentHeatFromSolution / (state.HeatCapacity - evaporated * state.SpecificHeat);

        return evaporated;
    }

    /// <summary>
    ///     Asks the server to put up to <paramref name="units"/> into the tile's air as vapor.
    /// </summary>
    /// <returns>The units that went.</returns>
    private float RaiseVapor(TileRef tileRef, ReagentId reagent, float units, float temperature)
    {
        units = (float)FixedPoint2.New(units);
        if (units <= 0f)
            return 0f;

        var ev = new KsTileEffectVaporEvent(tileRef.GridUid, tileRef.GridIndices, reagent, units, temperature);
        EntityManager.EventBus.RaiseEvent(EventSource.Local, ref ev);
        return ev.Handled ? units : 0f;
    }

    /// <summary>
    ///     The gas this effect boils into: its own, the reagent's Fluidmos-linked gas, or the gas whose reagent this is.
    /// </summary>
    public Gas? GetGas(ReagentPrototype reagentPrototype)
    {
        if (Gas is { } gas)
            return gas;

        if (_fluidmosPropertiesSystem.TryGetProperties(reagentPrototype.ID, out var properties) && properties.Linked)
            return (Gas)properties.GasIndex;

        return GetBoiledGas(reagentPrototype);
    }

    /// <summary>
    ///     Asks the server to put up to <paramref name="maxUnits"/> into the tile's air as gas.
    /// </summary>
    /// <returns>The units that boiled.</returns>
    private float RaiseBoil(
        TileRef tileRef,
        Gas gas,
        float maxUnits,
        float molesPerUnit,
        float sensibleEnergyPerUnit,
        float latentEnergyPerUnitFromAir,
        float minimumAirTemperature)
    {
        if (maxUnits <= 0f)
            return 0f;

        var ev = new KsTileEffectBoilEvent(
            tileRef.GridUid,
            tileRef.GridIndices,
            gas,
            maxUnits,
            molesPerUnit,
            sensibleEnergyPerUnit,
            latentEnergyPerUnitFromAir,
            minimumAirTemperature,
            Displace);
        EntityManager.EventBus.RaiseEvent(EventSource.Local, ref ev);
        return ev.BoiledUnits;
    }

    /// <summary>
    ///     The latent heat per unit this effect boils with: its own, or the reagent's Fluidmos one.
    /// </summary>
    public float GetLatentHeat(ReagentPrototype reagentPrototype)
    {
        if (LatentHeat is { } latentHeat)
            return latentHeat;

        return _fluidmosPropertiesSystem.TryGetProperties(reagentPrototype.ID, out var properties)
            ? properties.LatentHeat
            : KsPhaseMath.DefaultLatentHeat(reagentPrototype.BoilingPoint ?? 0f, reagentPrototype.SpecificHeat);
    }

    /// <summary>
    ///     Moles of <paramref name="gas"/> each boiled unit becomes: its own, the reagent's Fluidmos value when the reagent
    ///         is linked to that gas, or a gram per unit.
    /// </summary>
    public float GetMolesPerUnit(ReagentPrototype reagentPrototype, Gas gas)
    {
        if (MolesPerUnit is { } molesPerUnit)
            return molesPerUnit;

        if (_fluidmosPropertiesSystem.TryGetProperties(reagentPrototype.ID, out var properties) && properties.GasIndex == (int)gas)
            return properties.MolesPerUnit;

        return KsPhaseMath.MolesPerUnit(_atmosphereSystem.GasMolarMasses[(int)gas]);
    }

    private Gas? GetBoiledGas(ReagentPrototype reagentPrototype)
    {
        var gasReagents = _atmosphereSystem.GasReagents;

        for (var i = 0; i < gasReagents.Length; i++)
        {
            if (gasReagents[i] == reagentPrototype.ID)
                return (Gas)i;
        }

        return null;
    }

    /// <summary>
    ///     What one run of this effect works out before any of the reagent leaves, for the steps that move it.
    /// </summary>
    /// <param name="Air">The tile's air, or null where it has none.</param>
    /// <param name="Available">Units of the reagent no earlier effect has claimed.</param>
    /// <param name="MaxUnits">The most this run may boil. What evaporates is limited by <paramref name="Available"/> instead.</param>
    /// <param name="HeatCapacity">The solution's, without what earlier effects claimed.</param>
    private readonly record struct BoilState(
        TileRef TileRef,
        Solution Solution,
        GasMixture? Air,
        float Available,
        float MaxUnits,
        float Seconds,
        float MolesPerUnit,
        float HeatCapacity,
        float LatentHeat,
        float SpecificHeat,
        float LocalBoilingPoint);
}
