using System.Diagnostics.CodeAnalysis;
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
///     Condenses unlinked vapor past saturation out of a tile's air, by the law linked gas follows
///         (<see cref="KsTileCondensation"/>): oils rain out of cold air, solvents linger.
/// </summary>
/// <remarks>
///     <see cref="KsTileVaporSystem"/> has each tile looked at once per <see cref="KsCCVars.AtmosTileVaporCondenseInterval"/>, a
///         few of them each cycle, and <see cref="KsTileCondensationSystem"/> then makes the puddles, a few each tick.
/// </remarks>
public sealed partial class KsTileVaporCondensationSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private KsFluidmosPropertiesSystem _propertiesSystem = default!;
    [Dependency] private KsFluidmosTileSystem _tileSystem = default!;
    [Dependency] private KsTileCondensationSystem _condensationSystem = default!;
    [Dependency] private PuddleSystem _puddleSystem = default!;

    /// <summary>
    ///     Least of a reagent that condenses, in units a second, for as long as there is any past saturation to do so.
    /// </summary>
    private const float MinimumUnitsPerSecond = 0.01f / 3f;

    /// <summary>
    ///     How many times faster than its puddle dries a reagent has to condense. At 1, a drop would be gone again by the
    ///         time of the next, or a little before.
    /// </summary>
    private const float DryingMargin = 2f;

    private float _interval;
    private float _minimumUnits;

    public override void Initialize()
    {
        base.Initialize();

        // Not a number is no more than 0 either.
        Subs.CVar(_configurationManager, KsCCVars.AtmosTileVaporCondenseInterval, value => _interval = value > 0f ? MathF.Min(value, KsTileCondensationSystem.MaxSeconds) : 0f, invokeImmediately: true);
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
    ///     Has a tile condense for <paramref name="cycles"/> atmos cycles on one of the next ticks, if there is anything to.
    /// </summary>
    /// <returns>Whether there is.</returns>
    public bool TryQueue(EntityUid gridUid, Vector2i indices, GasMixture air, int cycles)
    {
        if (!MayCondense(gridUid, indices, air))
            return false;

        _condensationSystem.Queue(gridUid, indices, gas: null, cycles * _atmosphereSystem.RealAtmosTime());
        return true;
    }

    /// <summary>
    ///     Condenses <paramref name="seconds"/> worth of vapor out of a tile's air.
    /// </summary>
    /// <returns>What condensed, or null if nothing did.</returns>
    public Solution? Condense(GasMixture air, float seconds)
    {
        if (air.Fluid is not { } fluid)
            return null;

        var temperature = air.Temperature;
        var turn = GetTurn(air, seconds);
        var latentHeat = 0f;
        Solution? liquid = null;

        // Backwards, as using one up moves the last into its place.
        for (var i = fluid.Count - 1; i >= 0; i--)
        {
            if (!TryGetExcess(air, fluid, i, out var properties, out var moles))
                continue;

            var key = fluid.Reagents.GetKey(i);
            var amount = fluid.Reagents.GetAmount(i);
            var units = _condensationSystem.Round(turn.GetUnits(properties, moles, amount.Vapor / moles));
            if (units <= FixedPoint2.Zero)
                continue;

            turn.Condensed(properties, (float)units);
            latentHeat += (float)units * properties.LatentHeat;
            amount.Vapor = KsFluidAmount.Remainder(amount.Vapor, (float)units * properties.MolesPerUnit);
            fluid.SetAmount(key, amount);
            liquid ??= new Solution { Temperature = temperature };
            liquid.AddReagent(key.ToReagentId(), units);
        }

        if (liquid == null)
            return null;

        if (fluid.IsEmpty)
            air.Fluid = null;

        // The reverse of a puddle boiling into vapor: it changes places at the air's temperature, and only the latent heat is
        //     left behind.
        var heatCapacityAfter = _atmosphereSystem.GetHeatCapacity(air, applyScaling: true);
        if (heatCapacityAfter > Atmospherics.MinimumHeatCapacity)
            air.Temperature = temperature + latentHeat / heatCapacityAfter;

        return liquid;
    }

    private KsTileCondensation.Turn GetTurn(GasMixture air, float seconds)
    {
        return new KsTileCondensation.Turn(air, _atmosphereSystem.GetHeatCapacity(air, applyScaling: true), seconds, MinimumUnitsPerSecond);
    }

    /// <summary>
    ///     Whether there is enough past saturation for a puddle, or any at all where there is one already. Else every tile of a
    ///         thin cloud would get a puddle of its own too small to see, where now it gathers in the few there are.
    /// </summary>
    public bool MayCondense(EntityUid gridUid, Vector2i indices, GasMixture air)
    {
        if (air.Fluid is not { } fluid)
            return false;

        var excessUnits = 0f;
        var heatRoom = false;
        for (var i = 0; i < fluid.Count; i++)
        {
            if (!TryGetExcess(air, fluid, i, out var properties, out var moles))
                continue;

            var share = fluid.Reagents.GetAmount(i).Vapor / moles;
            excessUnits += KsTileCondensation.GetExcessMoles(properties, air, moles) / properties.MolesPerUnit * share;
            // Without room for its heat, nothing would come of it.
            heatRoom |= GetTurn(air, seconds: 1f).GetUnits(properties, moles, share).MaximumUnits >= (float)FixedPoint2.Epsilon;
        }

        return heatRoom
            && (excessUnits >= _minimumUnits || _puddleSystem.HasCachedPuddle(gridUid, indices))
            && _tileSystem.CanHoldPuddle(gridUid, indices);
    }

    /// <summary>
    ///     Whether a reagent is past saturation, and condenses fast enough to outlast its drying. A puddle of a reagent that
    ///         dries does so at a fixed rate, and out of the game. So thin fumes of it would be used up drop by drop, each
    ///         gone before the next, and stay in the air instead.
    /// </summary>
    /// <param name="moles">What the air holds of the reagent, whatever its data: its pressure is that of all of it.</param>
    private bool TryGetExcess(GasMixture air, KsFluidMixture fluid, int index, [NotNullWhen(true)] out KsFluidReagentProperties? properties, out float moles)
    {
        var prototype = fluid.Reagents.GetKey(index).Prototype;
        moles = 0f;
        if (!_propertiesSystem.TryGetProperties(prototype, out properties) || !(fluid.Reagents.GetAmount(index).Vapor > 0f))
            return false;

        for (var i = 0; i < fluid.Count; i++)
        {
            if (fluid.Reagents.GetKey(i).Prototype == prototype)
                moles += fluid.Reagents.GetAmount(i).Vapor;
        }

        var molesPerSecond = KsTileCondensation.GetCondensingMoles(properties, air, moles, seconds: 1f);
        return molesPerSecond > 0f
            && (!ProtoMan.TryIndex(prototype, out var reagentPrototype) ||
                molesPerSecond / properties.MolesPerUnit >= DryingMargin * (float)_puddleSystem.KsGetEvaporationSpeed(reagentPrototype));
    }
}
