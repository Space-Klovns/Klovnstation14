using Content.Server._KS14.TileEffects;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._KS14.Fluidmos;
using Content.Shared._KS14.Fluidmos.Ice;
using Content.Shared.Atmos;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;

namespace Content.Server._KS14.Fluidmos.Ice;

/// <summary>
///     Ice sheets' phase changes: melting back into the tile's puddle, subliming into thin air, taking in whatever of the
///         puddle is supercooled, and wasting away in vacuum or under a map's air
///         (<see cref="KsFluidDissipationSystem"/>).
/// </summary>
public sealed partial class KsIceSheetPhaseSystem : EntitySystem
{
    [Dependency] private KsFluidDissipationSystem _fluidDissipationSystem = default!;
    [Dependency] private KsFluidmosPropertiesSystem _propertiesSystem = default!;
    [Dependency] private KsIceSheetSystem _iceSheetSystem = default!;
    [Dependency] private KsTileEffectAtmosSystem _tileEffectAtmosSystem = default!;
    [Dependency] private PuddleSystem _puddleSystem = default!;
    [Dependency] private SharedSolutionContainerSystem _solutionContainerSystem = default!;

    /// <summary>
    ///     Melts what is above its melting point into the tile's puddle, sublimes linked reagents into thin air, freezes
    ///         what of the puddle is supercooled onto the sheet, and dissipates <paramref name="dissipatedUnits"/>.
    /// </summary>
    public void StepPhases(
        Entity<KsIceSheetComponent> sheet,
        EntityUid gridUid,
        Vector2i indices,
        float deltaTime,
        float referenceVolume,
        float dissipatedUnits)
    {
        if (!_solutionContainerSystem.TryGetSolution(sheet.Owner, KsIceSheetComponent.SolutionName, out var solutionEntity, out var solution))
            return;

        var transformComponent = Transform(sheet);
        var coordinates = transformComponent.Coordinates;
        // Made on the first reagent that melts, as most passes melt none.
        Solution? melted = null;
        var changed = false;

        // One walk for both, as each changes the temperature the next reagent sees.
        for (var i = solution.Contents.Count - 1; i >= 0; i--)
        {
            var (reagent, quantity) = solution.Contents[i];
            if (!_propertiesSystem.TryGetProperties(reagent.Prototype, out var properties))
                continue;

            var melts = properties.Freezable && properties.FusionHeat > 0f && solution.Temperature > properties.MeltingPoint;
            if (!melts && !(properties.Linked && properties.Volatile))
                continue;

            var heatCapacity = solution.GetHeatCapacity(ProtoMan);
            if (melts)
                changed |= MeltReagent(solution, reagent, (float)quantity, properties, heatCapacity, ref melted);
            else
                changed |= SublimeReagent(solution, reagent, (float)quantity, properties, gridUid, indices, deltaTime, referenceVolume, heatCapacity);
        }

        if (melted != null && melted.Volume > FixedPoint2.Zero)
        {
            melted.Temperature = solution.Temperature;
            _puddleSystem.TrySpillAt(coordinates, melted, out _, sound: false);
        }
        // Not when it has just melted into the puddle, which that left above the melting point.
        else if (FreezeSupercooledPuddle(solution, gridUid, indices))
        {
            changed = true;
        }

        if (changed)
            _solutionContainerSystem.UpdateChemicals(solutionEntity.Value);

        FinishSheet(sheet, solutionEntity.Value, gridUid, indices, dissipatedUnits, changed);
    }

    /// <summary>
    ///     Dissipates what is due, then deletes an emptied sheet or updates the looks of a changed one.
    /// </summary>
    private void FinishSheet(Entity<KsIceSheetComponent> sheet, Entity<SolutionComponent> solutionEntity, EntityUid gridUid,
        Vector2i indices, float dissipatedUnits, bool changed)
    {
        var solution = solutionEntity.Comp.Solution;

        if (dissipatedUnits > 0f && solution.Volume > FixedPoint2.Zero)
        {
            // Updates the chemicals itself.
            _fluidDissipationSystem.Dissipate(solutionEntity, gridUid, indices, dissipatedUnits);
            changed = true;
        }

        if (!changed)
            return;

        if (solution.Volume <= FixedPoint2.Zero)
        {
            // Out of the cache now rather than at shutdown, at the end of the tick: ice that freezes on this tile before
            //     then would otherwise go into this sheet and be deleted with it.
            _iceSheetSystem.UncacheSheet(sheet);
            QueueDel(sheet);
            return;
        }

        _iceSheetSystem.UpdateSheet(sheet);
    }

    /// <summary>
    ///     Melts what of one reagent the sheet's heat above its melting point pays for into <paramref name="melted"/>.
    /// </summary>
    /// <returns>Whether any melted.</returns>
    private bool MeltReagent(Solution solution, ReagentId reagent, float quantity, KsFluidReagentProperties properties,
        float heatCapacity, ref Solution? melted)
    {
        var temperature = solution.Temperature;
        var specificHeat = properties.SpecificHeat;

        // Melting u units takes their heat of fusion; at most enough to bring the sheet down to the melting point.
        var units = (float)FixedPoint2.New(MathF.Min(quantity,
            heatCapacity * (temperature - properties.MeltingPoint) / properties.FusionHeat));
        if (units <= 0f)
            return false;

        var removed = (float)solution.RemoveReagent(reagent, FixedPoint2.New(units));
        melted ??= new Solution();
        melted.AddReagent(reagent, FixedPoint2.New(removed));
        SetTemperatureAfterRemoving(solution, heatCapacity, temperature,
            removed * (specificHeat * properties.MeltingPoint + properties.FusionHeat), removed * specificHeat);

        // All of it melted: the melt holds the whole sheet's heat, less the fusion it took, which melting only as
        //     much as that pays for keeps at or above the melting point. The sheet's temperature is what it takes.
        if (solution.Volume <= FixedPoint2.Zero && removed > 0f)
            solution.Temperature = (heatCapacity * temperature - removed * properties.FusionHeat) / (removed * specificHeat);

        return true;
    }

    /// <summary>
    ///     Sublimes one linked reagent into thin air (<see cref="Sublime"/>), and takes the heat that carried off.
    /// </summary>
    /// <returns>Whether any sublimed.</returns>
    private bool SublimeReagent(Solution solution, ReagentId reagent, float quantity, KsFluidReagentProperties properties,
        EntityUid gridUid, Vector2i indices, float deltaTime, float referenceVolume, float heatCapacity)
    {
        var temperature = solution.Temperature;
        var specificHeat = properties.SpecificHeat;
        var removed = Sublime(solution, reagent, quantity, properties, gridUid, indices, deltaTime, referenceVolume, heatCapacity);
        if (removed <= 0f)
            return false;

        SetTemperatureAfterRemoving(solution, heatCapacity, temperature,
            removed * (specificHeat * temperature + properties.LatentHeat + properties.FusionHeat), removed * specificHeat);
        return true;
    }

    /// <summary>
    ///     Linked ice in thin air sublimes straight into the tile's gas, at the Hertz–Knudsen rate towards saturation, as
    ///         far as its own heat pays for. On a tile with no air of its own (space, or an airless grid) it sublimes into
    ///         vacuum, and the gas is lost to it, as anything vented there is.
    /// </summary>
    /// <param name="heatCapacity">The sheet's heat capacity, which pays the sublimation heat.</param>
    /// <returns>Units removed from the sheet.</returns>
    private float Sublime(
        Solution solution,
        ReagentId reagent,
        float available,
        KsFluidReagentProperties properties,
        EntityUid gridUid,
        Vector2i indices,
        float deltaTime,
        float referenceVolume,
        float heatCapacity)
    {
        // A sealed tile has nowhere for the gas to go. Anything else takes it, and a map's air or vacuum simply loses it.
        if (_tileEffectAtmosSystem.GetTileAir(gridUid, indices) is not { } tileMixture)
            return 0f;

        var air = tileMixture is { Volume: > 0f, Temperature: > 0f } ? tileMixture : null;

        var gas = (Gas)properties.GasIndex;
        var temperature = solution.Temperature;
        var saturationPressure = KsPhaseMath.SaturationPressure(properties.VaporizationEntropy, properties.BoilingPoint, temperature);
        var partialPressure = air != null ? air.GetMoles(gas) * Atmospherics.R * air.Temperature / air.Volume : 0f;
        if (saturationPressure <= partialPressure)
            return 0f;

        var coverage = MathF.Min(1f, (float)solution.Volume / referenceVolume);
        var flux = KsPhaseMath.HertzKnudsenFlux(KsFluidmos.PuddleHertzKnudsenAlpha, saturationPressure - partialPressure,
            properties.InverseSqrtTwoPiMR, temperature);
        var moles = flux * coverage * deltaTime;
        if (air != null)
            moles = MathF.Min(moles, (saturationPressure - partialPressure) * air.Volume / (Atmospherics.R * air.Temperature));

        // The sublimation heat comes out of the sheet, so no more goes than cools it to where its vapor pressure meets
        //     the air's, or the floor of the curve in vacuum.
        var sublimationHeat = properties.LatentHeat + properties.FusionHeat;
        var excessTemperature = temperature - KsPhaseMath.BoilingPointAt(properties.VaporizationEntropy, properties.BoilingPoint, partialPressure);
        if (excessTemperature <= 0f)
            return 0f;

        var heatLimit = excessTemperature * heatCapacity / (sublimationHeat + excessTemperature * properties.SpecificHeat);
        var units = (float)FixedPoint2.New(MathF.Min(MathF.Min(moles / properties.MolesPerUnit, available), heatLimit));
        if (units <= 0f)
            return 0f;

        if (!_tileEffectAtmosSystem.TryAddGas(gridUid, indices, gas, units * properties.MolesPerUnit,
                sensibleEnergy: units * properties.SpecificHeat * temperature))
            return 0f;

        return (float)solution.RemoveReagent(reagent, FixedPoint2.New(units));
    }

    /// <summary>
    ///     Freezes onto the sheet whatever of the tile's puddle is below its melting point and already frozen in the sheet,
    ///         as far as the puddle's heat deficit pays for, as <c>FreezeTileEffect</c> freezes it: the freezing warms what
    ///         is left to the melting point, and the ice leaves at it.
    /// </summary>
    /// <remarks>
    ///     Ice seeds the freezing of liquid that touches it. Air too thin for a reagent to freeze on its own boils it
    ///         instead (<c>FreezeTileEffect</c>), cooling it below its melting point, and a spaced room would otherwise keep
    ///         that supercooled puddle beside the ice it froze earlier for ever. This way a tile seldom holds one reagent as
    ///         both. Only tiles with ice get here, so puddles without any cost nothing.
    /// </remarks>
    /// <returns>Whether anything froze into <paramref name="ice"/>.</returns>
    private bool FreezeSupercooledPuddle(Solution ice, EntityUid gridUid, Vector2i indices)
    {
        if (ice.Volume <= FixedPoint2.Zero ||
            !_puddleSystem.TryGetCachedPuddle(gridUid, indices, out var puddle) ||
            !_solutionContainerSystem.ResolveSolution(puddle.Owner, puddle.Comp.SolutionName, ref puddle.Comp.Solution, out var puddleSolution) ||
            puddle.Comp.Solution is not { } puddleSolutionEntity ||
            puddleSolution.Volume <= FixedPoint2.Zero)
            return false;

        var froze = false;
        for (var i = puddleSolution.Contents.Count - 1; i >= 0; i--)
        {
            var (reagent, quantity) = puddleSolution.Contents[i];
            if (!ice.ContainsPrototype(reagent.Prototype) ||
                !_propertiesSystem.TryGetProperties(reagent.Prototype, out var properties) ||
                !properties.Freezable ||
                properties.FusionHeat <= 0f)
                continue;

            var meltingPoint = properties.MeltingPoint;
            var temperature = puddleSolution.Temperature;
            if (temperature >= meltingPoint)
                continue;

            // Freezing u units at the melting point leaves (C - u c) T' + u c Tm = C T + u Lf; at T' = Tm, u = C (Tm - T) / Lf.
            var heatCapacity = puddleSolution.GetHeatCapacity(ProtoMan);
            var units = (float)FixedPoint2.New(MathF.Min((float)quantity, heatCapacity * (meltingPoint - temperature) / properties.FusionHeat));
            if (units <= 0f)
                continue;

            var removed = (float)puddleSolution.RemoveReagent(reagent, FixedPoint2.New(units));
            if (removed <= 0f)
                continue;

            var frozen = new Solution();
            frozen.AddReagent(reagent, FixedPoint2.New(removed));
            SetFreezingTemperatures(puddleSolution, frozen, properties, heatCapacity, temperature, removed);

            // Merges the temperature by heat capacity.
            ice.AddSolution(frozen, ProtoMan);
            froze = true;
        }

        if (froze)
            _solutionContainerSystem.UpdateChemicals(puddleSolutionEntity);

        return froze;
    }

    /// <summary>
    ///     Shares a puddle's heat between what is left of it and the <paramref name="removed"/> units frozen out of it:
    ///         the ice leaves at the melting point. If nothing is left, the ice holds all the heat, which freezing all of
    ///         it raised no further than the melting point.
    /// </summary>
    /// <param name="heatCapacity">The puddle's, from before the units left it.</param>
    /// <param name="temperature">The puddle's, from before they froze.</param>
    private static void SetFreezingTemperatures(Solution puddleSolution, Solution frozen, KsFluidReagentProperties properties,
        float heatCapacity, float temperature, float removed)
    {
        var meltingPoint = properties.MeltingPoint;
        var specificHeat = properties.SpecificHeat;
        var remainingHeatCapacity = heatCapacity - removed * specificHeat;
        if (remainingHeatCapacity > 0f && puddleSolution.Volume > FixedPoint2.Zero)
        {
            frozen.Temperature = meltingPoint;
            puddleSolution.Temperature = (heatCapacity * temperature + removed * properties.FusionHeat - removed * specificHeat * meltingPoint)
                                         / remainingHeatCapacity;
        }
        else
        {
            frozen.Temperature = (heatCapacity * temperature + removed * properties.FusionHeat) / (removed * specificHeat);
        }
    }

    /// <summary>
    ///     Sets a solution's temperature after units left it carrying <paramref name="energyRemoved"/> joules.
    /// </summary>
    private static void SetTemperatureAfterRemoving(Solution solution, float heatCapacity, float temperature, float energyRemoved, float heatCapacityRemoved)
    {
        var remaining = heatCapacity - heatCapacityRemoved;
        if (remaining > 0f)
            solution.Temperature = MathF.Max((heatCapacity * temperature - energyRemoved) / remaining, Atmospherics.TCMB);
    }
}
