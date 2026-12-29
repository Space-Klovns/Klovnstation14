using Content.Server._KS14.TileEffects;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._KS14.Atmos.FoamBlanket;
using Content.Shared._KS14.Temperature;
using Content.Shared.Atmos;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Fluids.Components;
using Content.Shared.Temperature.HeatContainer;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Atmos.FoamBlanket;

/// <summary>
///     Drains foam blankets and boils them off, trading heat with the puddles under them, the air over them and the fires
///         by them. Laying them is in the shared system.
/// </summary>
public sealed partial class KsFoamBlanketSystem : KsSharedFoamBlanketSystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private KsAirHeatExchangeSystem _airHeatExchangeSystem = default!;
    [Dependency] private KsTileEffectAtmosSystem _tileEffectAtmosSystem = default!;
    [Dependency] private PuddleSystem _puddleSystem = default!;
    [Dependency] private SharedSolutionContainerSystem _solutionContainerSystem = default!;

    /// <summary>
    ///     The area, in m², of a tile's floor, which a blanket covers and radiates from.
    /// </summary>
    private const float TileArea = 1f;

    /// <summary>
    ///     Whether the blanket keeps gas from catching fire, and what is in it from burning: only while the air over it
    ///         is cooler than the foam's boiling point.
    /// </summary>
    /// <remarks>
    ///     Above it, the foam is boiling, and the gas burns by itself: plasma burns from 373 K, the foam's boiling point,
    ///         without any flame to light it. So a blanket can stop a spark, or a fire spreading onto cool air, but
    ///         not a fire that has heated the air it burns in. Venting or carbon dioxide is for that.
    ///     A tile with no air has nothing to burn, so it does not matter, and vacuum counts as cold.
    /// </remarks>
    public static bool HoldsBackGasFire(KsFoamBlanketComponent component, GasMixture? air)
        => air == null || air.Temperature < component.BoilingPoint;

    /// <summary>
    ///     Whether a foam blanket on the tile keeps a gas fire from starting there. See <see cref="HoldsBackGasFire"/>.
    /// </summary>
    public bool SmothersIgnition(EntityUid gridUid, Vector2i tile, GasMixture? air)
        => TryGetBlanket(gridUid, tile, out var blanket) && HoldsBackGasFire(blanket.Comp, air);

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _gameTiming.CurTime;

        var enumerator = EntityQueryEnumerator<KsFoamBlanketComponent>();
        while (enumerator.MoveNext(out var uid, out var blanketComponent))
        {
            if (blanketComponent.DissolveEndTime is { } dissolveEndTime)
            {
                if (curTime >= dissolveEndTime)
                    QueueDel(uid);

                continue;
            }

            if (curTime < blanketComponent.NextUpdate)
                continue;

            blanketComponent.NextUpdate += blanketComponent.UpdateInterval;

            var seconds = (float)blanketComponent.UpdateInterval.TotalSeconds;
            SetFoam((uid, blanketComponent), blanketComponent.Foam - blanketComponent.DecayRate * seconds);
            Boil((uid, blanketComponent), seconds);
            BoilFromRadiatedFire((uid, blanketComponent), seconds);

            if (blanketComponent.Foam <= 0f)
                // Dissolves rather than vanishing; removed once the dissolve has played.
                StartDissolving((uid, blanketComponent));
            else
                // Every update rather than in steps: blankets are few and update once a second, and the client's
                //     fade follows the foam level.
                Dirty(uid, blanketComponent);
        }
    }

    /// <summary>
    ///     Trades heat with the puddle under the blanket and the air over it, and boils foam off into the tile's air
    ///         with what takes it past its boiling point: the puddle's heat if there is a puddle hotter than that, or
    ///         else the air's if that is.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The puddle conducts into the foam (<see cref="ExchangeHeatWithPuddle"/>), and the foam into the air, by
    ///             conduction and radiation (<see cref="ExchangeHeatWithAir"/>), so a blanket cools a puddle below its
    ///             boiling point too, and room air cools the blanket, slowly.
    ///     </para>
    ///     <para>
    ///         Boiling a unit takes <c>c (T_boil - T_foam) + L</c>, and puts the unit into the air as gas carrying
    ///             <c>c T_boil</c>. The latent heat leaves with the vapor, as
    ///             <see cref="Content.Server.Chemistry.TileReactions.ExtinguishTileReaction"/> and
    ///             <see cref="Shared._KS14.TileEffects.Effects.BoilTileEffect"/> account it. Only a sealed tile, with no
    ///             mixture at all, stops any of this. A map's air and vacuum are baths: they take the heat and the gas and
    ///             stay as they are, so hot planet air boils foam at the full rate, without cooling.
    ///     </para>
    /// </remarks>
    private void Boil(Entity<KsFoamBlanketComponent> blanket, float seconds)
    {
        if (blanket.Comp.Foam <= 0f || blanket.Comp.LocalGridUid is not { } gridUid)
            return;

        var component = blanket.Comp;
        var tile = component.LocalTile;

        if (_tileEffectAtmosSystem.GetTileAir(gridUid, tile) is not { } mixture)
            return;

        BoilSuperheatedFoam(blanket, gridUid, tile);
        if (component.Foam <= 0f)
            return;

        // The puddle first: it is what the blanket lies on, and what has to be kept from relighting.
        if (ExchangeHeatWithPuddle(blanket, gridUid, tile, seconds) || component.Foam <= 0f)
            return;

        ExchangeHeatWithAir(blanket, gridUid, tile, seconds);

        if (mixture.Temperature <= component.BoilingPoint)
            return;

        var energyPerUnit = GetEnergyPerUnit(component);

        var airHeatCapacity = _atmosphereSystem.GetHeatCapacity(mixture, applyScaling: true);
        if (airHeatCapacity < Atmospherics.MinimumHeatCapacity)
            return;

        var airBoiled = MathF.Min(GetAirBoilRate(component, mixture.Temperature) * seconds, component.Foam);
        if (!mixture.Immutable)
            airBoiled = MathF.Min(airBoiled, (mixture.Temperature - component.BoilingPoint) * airHeatCapacity / energyPerUnit);

        if (airBoiled <= 0f)
            return;

        // The air pays before the gas joins it, so the gas is added at the energy it actually carries.
        if (!mixture.Immutable)
            mixture.Temperature -= airBoiled * energyPerUnit / airHeatCapacity;

        AddBoiledGas(blanket, gridUid, tile, airBoiled);
    }

    /// <summary>
    ///     Boils off, at once, as much of foam above its boiling point as its heat over that point boils, leaving the
    ///         rest at the boiling point: foam laid hotter than that cannot lie there as liquid.
    /// </summary>
    private void BoilSuperheatedFoam(Entity<KsFoamBlanketComponent> blanket, EntityUid gridUid, Vector2i tile)
    {
        var component = blanket.Comp;
        if (component.Heat.Temperature <= component.BoilingPoint || component.LatentHeat <= 0f)
            return;

        var excessHeat = (component.Heat.Temperature - component.BoilingPoint) * component.Heat.HeatCapacity;
        var boiled = MathF.Min(component.Foam, excessHeat / component.LatentHeat);
        if (!AddBoiledGas(blanket, gridUid, tile, boiled) || component.Foam <= 0f)
            return;

        component.Heat = new HeatContainer(component.Heat.HeatCapacity, component.BoilingPoint);
    }

    /// <summary>
    ///     Conducts heat between the blanket and the puddle under it, if there is one, and boils off foam with what
    ///         would take it past its boiling point.
    /// </summary>
    /// <remarks>
    ///     The foam's capacity is tiny against <see cref="KsFoamBlanketComponent.PuddleConductance"/>, so a puddle hotter
    ///         than the boiling point brings it there almost at once. From then it holds there, and what flows on boils
    ///         it, at most <see cref="KsFoamBlanketComponent.PuddleBoilRate"/>: the puddle pays only for what boils.
    /// </remarks>
    /// <returns>Whether any foam boiled.</returns>
    private bool ExchangeHeatWithPuddle(Entity<KsFoamBlanketComponent> blanket, EntityUid gridUid, Vector2i tile, float seconds)
    {
        var component = blanket.Comp;
        if (!_puddleSystem.TryGetCachedPuddle(gridUid, tile, out Entity<PuddleComponent> puddle) ||
            !_solutionContainerSystem.ResolveSolution(puddle.Owner, puddle.Comp.SolutionName, ref puddle.Comp.Solution, out var solution) ||
            puddle.Comp.Solution is not { } solutionEntity)
            return false;

        var puddleCapacity = solution.GetHeatCapacity(ProtoMan);
        if (puddleCapacity <= 0f)
            return false;

        var foamHeat = component.Heat;
        var toFoam = KsThermalTransfer.ExchangeQuery(foamHeat.HeatCapacity, foamHeat.Temperature,
            puddleCapacity, solution.Temperature, component.PuddleConductance, seconds);

        var boiled = 0f;
        if (foamHeat.Temperature + toFoam / foamHeat.HeatCapacity > component.BoilingPoint)
        {
            // Warmed to its boiling point, then held there while the puddle conducts into it.
            toFoam = MathF.Max(0f, (component.BoilingPoint - foamHeat.Temperature) * foamHeat.HeatCapacity);
            var boilingHeat = -KsThermalTransfer.ExchangeWithReservoirQuery(puddleCapacity, solution.Temperature - toFoam / puddleCapacity,
                component.BoilingPoint, component.PuddleConductance, seconds);

            boiled = MathF.Min(MathF.Min(component.PuddleBoilRate * seconds, component.Foam), boilingHeat / component.LatentHeat);
        }

        // Before any boils off: this is the heat that all of the foam takes, and less foam would be left hotter by it.
        HeatContainerHelpers.AddHeat(ref component.Heat, toFoam);

        if (boiled <= 0f || !AddBoiledGas(blanket, gridUid, tile, boiled))
            boiled = 0f;

        var fromPuddle = toFoam + boiled * component.LatentHeat;
        if (fromPuddle != 0f)
            _solutionContainerSystem.AddThermalEnergy(solutionEntity, -fromPuddle);

        return boiled > 0f;
    }

    /// <summary>
    ///     Conducts and radiates heat between the blanket and the air over it, without taking the foam past its
    ///         boiling point: air hot enough to boil it does so at the rates in <see cref="Boil"/>.
    /// </summary>
    private void ExchangeHeatWithAir(Entity<KsFoamBlanketComponent> blanket, EntityUid gridUid, Vector2i tile, float seconds)
    {
        var component = blanket.Comp;
        var foamHeat = component.Heat;

        var toFoam = _airHeatExchangeSystem.ExchangeWithTile(gridUid, tile, foamHeat.HeatCapacity, foamHeat.Temperature,
            component.AirConductance, TileArea, seconds,
            emissivity: component.Emissivity,
            maxHeat: (component.BoilingPoint - foamHeat.Temperature) * foamHeat.HeatCapacity);

        if (toFoam != 0f)
            HeatContainerHelpers.AddHeat(ref component.Heat, toFoam);
    }

    /// <summary>
    ///     How fast foam may boil off into air at <paramref name="airTemperature"/>: <see cref="KsFoamBlanketComponent.FireBoilRate"/>
    ///         per 1000 K above the boiling point, but never less than <see cref="KsFoamBlanketComponent.BoilRate"/>.
    /// </summary>
    /// <remarks>
    ///     With the default numbers the two agree 100 K above the boiling point, so foam over air up to that is unchanged,
    ///         and only air hotter than that, as a gas fire's is, boils it faster.
    /// </remarks>
    private static float GetAirBoilRate(KsFoamBlanketComponent component, float airTemperature)
        => MathF.Max(component.BoilRate, component.FireBoilRate * (airTemperature - component.BoilingPoint) / 1000f);

    /// <summary>
    ///     A full gas fire on a neighbouring tile is radiating into the blanket here, if there is one. Remembers each such
    ///         neighbour, at its hottest since the last update, which <see cref="BoilFromRadiatedFire"/> then boils the foam
    ///         with.
    /// </summary>
    /// <remarks>
    ///     Only remembered here, since a fire radiates once per atmos cycle into each neighbour, and how often that is
    ///         depends on the server's load. Boiling on the blanket's own update keeps the rate per second.
    /// </remarks>
    public void ExposeToRadiatedFire(EntityUid gridUid, Vector2i tile, Vector2i burningTile, float burningTemperature)
    {
        if (!TryGetBlanket(gridUid, tile, out var blanket))
            return;

        var radiatingTiles = blanket.Comp.RadiatingTiles;
        if (!radiatingTiles.TryGetValue(burningTile, out var temperature) || burningTemperature > temperature)
            radiatingTiles[burningTile] = burningTemperature;
    }

    /// <summary>
    ///     Boils foam off with heat from each gas fire that has radiated into the blanket since the last update, at the
    ///         rate <see cref="GetAirBoilRate"/> gives for that fire's air now, paid for out of that air, which is never
    ///         cooled below the boiling point. The vapor joins the blanket's own tile, as <see cref="Boil"/>'s does.
    /// </summary>
    /// <remarks>
    ///     Each neighbour adds its own share, so a blanket with fire on several sides goes faster.
    /// </remarks>
    private void BoilFromRadiatedFire(Entity<KsFoamBlanketComponent> blanket, float seconds)
    {
        var component = blanket.Comp;
        if (component.RadiatingTiles.Count == 0)
            return;

        var energyPerUnit = GetEnergyPerUnit(component);
        if (component.LocalGridUid is { } gridUid && energyPerUnit > 0f)
        {
            foreach (var burningTile in component.RadiatingTiles.Keys)
            {
                if (component.Foam <= 0f)
                    break;

                if (_atmosphereSystem.GetTileMixture((gridUid, null, null), null, burningTile, excite: true) is not { Immutable: false } burningAir)
                    continue;

                var excess = burningAir.Temperature - component.BoilingPoint;
                var heatCapacity = _atmosphereSystem.GetHeatCapacity(burningAir, applyScaling: true);
                if (excess <= 0f || heatCapacity < Atmospherics.MinimumHeatCapacity)
                    continue;

                var boiled = MathF.Min(MathF.Min(GetAirBoilRate(component, burningAir.Temperature) * seconds, component.Foam),
                    excess * heatCapacity / energyPerUnit);
                if (boiled <= 0f)
                    continue;

                // The fire's air pays before the gas joins the blanket's tile, as in Boil.
                burningAir.Temperature -= boiled * energyPerUnit / heatCapacity;
                AddBoiledGas(blanket, gridUid, component.LocalTile, boiled);
            }
        }

        component.RadiatingTiles.Clear();
    }

    /// <summary>
    ///     Spends heat from a chemfire boiling away the foam blanket over it, if there is one: how a hot fire fights
    ///         the foam smothering it.
    /// </summary>
    /// <remarks>
    ///     Boiling a unit takes what <see cref="Boil"/> takes from a puddle, and its vapor joins the air the same way.
    /// </remarks>
    /// <param name="energy">The most heat, in joules, to spend.</param>
    /// <returns>The heat actually spent, in joules.</returns>
    public float HeatBlanket(EntityUid gridUid, Vector2i tile, float energy)
    {
        if (energy <= 0f || !TryGetBlanket(gridUid, tile, out var blanket))
            return 0f;

        var component = blanket.Comp;
        var energyPerUnit = GetEnergyPerUnit(component);
        if (energyPerUnit <= 0f)
            return 0f;

        var boiled = MathF.Min(component.Foam, energy / energyPerUnit);
        if (boiled <= 0f || !AddBoiledGas(blanket, gridUid, tile, boiled))
            return 0f;

        if (component.Foam <= 0f)
            StartDissolving(blanket);
        else
            Dirty(blanket);

        return boiled * energyPerUnit;
    }

    /// <returns>False on a sealed tile, in which case nothing changed.</returns>
    private bool AddBoiledGas(Entity<KsFoamBlanketComponent> blanket, EntityUid gridUid, Vector2i tile, float boiled)
    {
        var component = blanket.Comp;
        if (!_tileEffectAtmosSystem.TryAddBoiledGas(gridUid, tile, component.BoiledGas, boiled, boiled * component.SpecificHeat * component.BoilingPoint))
            return false;

        SetFoam(blanket, component.Foam - boiled);
        return true;
    }
}
