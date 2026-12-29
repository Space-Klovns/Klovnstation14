using Content.Server.Atmos.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;
using Robust.Shared.Configuration;

namespace Content.Server._KS14.Fluidmos.Vapor;

/// <summary>
///     Condenses unlinked vapor past saturation out of a tile's air into its puddle, by the law linked gas follows
///         (<see cref="KsTileCondensation"/>): oils rain out of cold air, solvents linger.
/// </summary>
/// <remarks>
///     <see cref="KsTileVaporSystem"/> calls it, for each tile once per <see cref="KsCCVars.AtmosTileVaporCondenseInterval"/>.
///         Tiles take turns, so the puddles of a big cloud don't all change in one tick.
/// </remarks>
public sealed partial class KsTileVaporCondensationSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private KsFluidmosPropertiesSystem _propertiesSystem = default!;
    [Dependency] private KsFluidmosTileSystem _tileSystem = default!;
    [Dependency] private PuddleSystem _puddleSystem = default!;

    /// <summary>
    ///     Longest interval that counts, in seconds. Condensing takes minutes, so steps this long are still small ones.
    /// </summary>
    private const float MaxInterval = 60f;

    private float _interval;
    private float _minimumUnits;

    public override void Initialize()
    {
        base.Initialize();

        // Not a number is no more than 0 either.
        Subs.CVar(_configurationManager, KsCCVars.AtmosTileVaporCondenseInterval, value => _interval = value > 0f ? MathF.Min(value, MaxInterval) : 0f, invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.AtmosTileVaporCondenseMinimumUnits, value => _minimumUnits = value > 0f ? value : 0f, invokeImmediately: true);
    }

    /// <summary>
    ///     Atmos cycles between two turns of a tile.
    /// </summary>
    public int GetPeriod()
    {
        return Math.Max(1, (int)MathF.Round(_interval / _atmosphereSystem.RealAtmosTime()));
    }

    /// <summary>
    ///     Whether it is a tile's turn in a cycle, given <see cref="GetPeriod"/>.
    /// </summary>
    public static bool IsDue(Vector2i indices, int cycle, int period)
    {
        return (cycle + indices.X + 2 * indices.Y) % period == 0;
    }

    /// <summary>
    ///     Condenses <paramref name="cycles"/> atmos cycles' worth of vapor out of a tile's air.
    /// </summary>
    /// <returns>Whether any condensed, so that there may be more to come.</returns>
    public bool Condense(EntityUid gridUid, Vector2i indices, GasMixture air, int cycles)
    {
        if (air.Fluid is not { } fluid || !MayCondense(gridUid, indices, air, fluid))
            return false;

        var temperature = air.Temperature;
        var seconds = cycles * _atmosphereSystem.RealAtmosTime();
        var heatCapacity = _atmosphereSystem.GetHeatCapacity(air, applyScaling: true);
        var latentHeat = 0f;
        Solution? liquid = null;

        // Backwards, as using one up moves the last into its place. All of them start from the same temperature.
        for (var i = fluid.Count - 1; i >= 0; i--)
        {
            var key = fluid.Reagents.GetKey(i);
            if (!_propertiesSystem.TryGetProperties(key.Prototype, out var properties))
                continue;

            var amount = fluid.Reagents.GetAmount(i);
            var units = KsTileCondensation.GetCondensingUnits(properties, air, amount.Vapor, heatCapacity, seconds);
            if (units <= 0f)
                continue;

            amount.Vapor = KsFluidAmount.Remainder(amount.Vapor, units * properties.MolesPerUnit);
            fluid.SetAmount(key, amount);
            latentHeat += units * properties.LatentHeat;
            liquid ??= new Solution { Temperature = temperature };
            liquid.AddReagent(key.ToReagentId(), FixedPoint2.New(units));
        }

        if (liquid == null)
            return false;

        if (fluid.IsEmpty)
            air.Fluid = null;

        // The reverse of a puddle boiling into vapor: it changes places at the air's temperature, and only the latent heat is
        //     left behind.
        var heatCapacityAfter = _atmosphereSystem.GetHeatCapacity(air, applyScaling: true);
        if (heatCapacityAfter > Atmospherics.MinimumHeatCapacity)
            air.Temperature = temperature + latentHeat / heatCapacityAfter;

        _tileSystem.QueueCondensate(gridUid, indices, liquid);
        // Atmos has to spread that heat, or the tile would warm up on its own and stop.
        _atmosphereSystem.GetGridTileMixture(gridUid, indices, excite: true);
        return true;
    }

    /// <summary>
    ///     Whether there is enough past saturation for a puddle, or any at all where there is one already. Else every tile of a
    ///         thin cloud would get a puddle of its own too small to see, where now it gathers in the few there are.
    /// </summary>
    private bool MayCondense(EntityUid gridUid, Vector2i indices, GasMixture air, KsFluidMixture fluid)
    {
        var excessUnits = 0f;
        for (var i = 0; i < fluid.Count; i++)
        {
            if (_propertiesSystem.TryGetProperties(fluid.Reagents.GetKey(i).Prototype, out var properties))
                excessUnits += KsTileCondensation.GetExcessMoles(properties, air, fluid.Reagents.GetAmount(i).Vapor) / properties.MolesPerUnit;
        }

        return excessUnits > 0f
            && (excessUnits >= _minimumUnits || _puddleSystem.HasCachedPuddle(gridUid, indices))
            && _tileSystem.CanHoldPuddle(gridUid, indices);
    }
}
