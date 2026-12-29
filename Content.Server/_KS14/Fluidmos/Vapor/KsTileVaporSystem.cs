using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.FixedPoint;
using Robust.Shared.Configuration;

namespace Content.Server._KS14.Fluidmos.Vapor;

/// <summary>
///     Spreads unlinked vapor between tiles, on its own, whatever LINDA is doing: it moves gas only, and lets air of even
///         gas sleep however uneven its vapor. Wind, breaches and everything else that moves a whole
///         <see cref="GasMixture"/> carry the vapor along by themselves.
/// </summary>
/// <remarks>
///     <c>AtmosphereSystem.Klovn.Vapor.cs</c> calls it, once per cycle and grid, within atmos's time budget. A tile holding
///         vapor is woken whenever LINDA has it active or lets go of it, which every change to a tile's air makes happen,
///         and rests once it is even with its neighbours, has no traces left to fade and condenses nothing
///         (<see cref="KsTileVaporCondensationSystem"/>).
/// </remarks>
public sealed partial class KsTileVaporSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private KsFluidmosPropertiesSystem _propertiesSystem = default!;
    [Dependency] private KsTileVaporCondensationSystem _condensationSystem = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private EntityQuery<GridAtmosphereComponent> _gridAtmosphereQuery = default!;
    [Dependency] private EntityQuery<KsTileVaporComponent> _vaporQuery = default!;

    /// <summary>
    ///     Stands in for the vapor of a tile without any while it shares, so one that gets none makes no table. Empty outside
    ///         <see cref="Share"/>.
    /// </summary>
    private readonly KsFluidMixture _dryFluid = new();

    /// <summary>
    ///     Highest settled ratio that counts. At 1 a tile would be even with an empty one, and clouds would never spread.
    /// </summary>
    private const float MaxSettledRatio = 0.5f;

    private float _minimumMoles;
    private float _settledRatio;
    private float _traceSeconds;

    /// <summary>
    ///     Whether vapor spreads. Off, it stays where it is.
    /// </summary>
    public bool Enabled { get; private set; }

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.AtmosTileVaporMinimumMoles, value => _minimumMoles = MathF.Max(value, Atmospherics.GasMinMoles), invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.AtmosTileVaporSettledRatio, value => _settledRatio = Math.Clamp(value, 0f, MaxSettledRatio), invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.AtmosTileVaporTraceSeconds, value => _traceSeconds = value, invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.AtmosTileVapor, SetEnabled, invokeImmediately: true);
    }

    private void SetEnabled(bool enabled)
    {
        Enabled = enabled;
        if (enabled)
            _atmosphereSystem.KsWakeAllTileVapor();
    }

    /// <summary>
    ///     Puts vapor into a tile's air at that air's temperature.
    /// </summary>
    /// <returns>False if the tile has no air of its own to hold it.</returns>
    public bool TryAddVapor(EntityUid gridUid, Vector2i indices, KsFluidReagentKey key, float moles)
    {
        if (!(moles > 0f) || _atmosphereSystem.GetGridTileMixture(gridUid, indices, excite: true) is not { Immutable: false } air)
            return false;

        var vapor = new KsFluidMixture(capacity: 1);
        vapor.SetAmount(key, new KsFluidAmount(0f, 0f, moles));
        MergeVapor(air, vapor, air.Temperature);
        return true;
    }

    /// <summary>
    ///     Lets vapor out over a tile. It goes where gas let out there would: into the tile's air, or lost to the sky of a
    ///         planet or to space.
    /// </summary>
    /// <param name="gridUid">The tile's grid, or null off any grid.</param>
    /// <param name="mapUid">The map the tile is on, whose air it has if it has none of its own.</param>
    /// <returns>False if the tile has no air at all, as inside a wall, so that nothing was let out.</returns>
    public bool ReleaseVapor(EntityUid? gridUid, EntityUid? mapUid, Vector2i indices, KsFluidMixture vapor, float temperature)
    {
        if (_atmosphereSystem.GetTileMixture(gridUid, mapUid, indices, excite: true) is not { } air)
            return false;

        MergeVapor(air, vapor, temperature);
        return true;
    }

    private void MergeVapor(GasMixture air, KsFluidMixture vapor, float temperature)
    {
        if (!vapor.IsEmpty)
            _atmosphereSystem.Merge(air, new GasMixture(air.Volume) { Temperature = temperature, Fluid = vapor });
    }

    /// <summary>
    ///     Has a tile holding vapor share it from the next cycle on.
    /// </summary>
    public void Wake(EntityUid gridUid, TileAtmosphere tile)
    {
        if (Enabled && !TerminatingOrDeleted(gridUid))
            EnsureComp<KsTileVaporComponent>(gridUid).Awake.Add(tile);
    }

    /// <summary>
    ///     Whether a cycle was cut short by atmos's time budget and has tiles left.
    /// </summary>
    public bool IsMidCycle(EntityUid gridUid)
    {
        return _vaporQuery.TryComp(gridUid, out var vaporComponent) && vaporComponent.Run.Count > 0;
    }

    /// <param name="cycle">The number <see cref="Continue"/> is then given.</param>
    public void StartCycle(EntityUid gridUid, int cycle)
    {
        if (!_vaporQuery.TryComp(gridUid, out var vaporComponent))
            return;

        foreach (var tile in vaporComponent.Awake)
        {
            vaporComponent.Run.Enqueue(tile);
        }

        if (vaporComponent.Resting.Count > 0 && _gridAtmosphereQuery.TryComp(gridUid, out var gridAtmosphereComponent))
            QueueResting(vaporComponent, gridAtmosphereComponent, cycle);
    }

    /// <summary>
    ///     Adds the resting tiles whose turn it is to condense to the cycle.
    /// </summary>
    private void QueueResting(KsTileVaporComponent vaporComponent, GridAtmosphereComponent gridAtmosphereComponent, int cycle)
    {
        var period = _condensationSystem.GetPeriod();
        foreach (var indices in vaporComponent.Resting)
        {
            if (!KsTileVaporCondensationSystem.IsDue(indices, cycle, period))
                continue;

            // Unlike adding, removing doesn't disturb the enumeration.
            if (_atmosphereSystem.KsGetVaporTile(gridAtmosphereComponent, indices) is not { } tile || vaporComponent.Awake.Contains(tile))
                vaporComponent.Resting.Remove(indices);
            else
                vaporComponent.Run.Enqueue(tile);
        }
    }

    /// <summary>
    ///     Spreads and condenses the vapor of up to <paramref name="tiles"/> tiles.
    /// </summary>
    /// <returns>Whether the cycle is done.</returns>
    public bool Continue(EntityUid gridUid, int cycle, int tiles)
    {
        if (!_vaporQuery.TryComp(gridUid, out var vaporComponent))
            return true;

        var period = _condensationSystem.GetPeriod();
        while (tiles-- > 0 && vaporComponent.Run.TryDequeue(out var tile))
        {
            if (tile.Air is not { Fluid: not null, Immutable: false } air)
            {
                vaporComponent.Awake.Remove(tile);
                vaporComponent.Handled.Add(tile.GridIndices);
                continue;
            }

            var due = KsTileVaporCondensationSystem.IsDue(tile.GridIndices, cycle, period);
            Handle(vaporComponent, gridUid, tile, air, cycle, due ? period : 0);
        }

        return vaporComponent.Run.Count == 0;
    }

    /// <param name="condensingCycles">Cycles to condense for, or 0 if it isn't the tile's turn.</param>
    private void Handle(KsTileVaporComponent vaporComponent, EntityUid gridUid, TileAtmosphere tile, GasMixture air, int cycle, int condensingCycles)
    {
        var awake = vaporComponent.Awake.Contains(tile);
        var unsettled = awake && Spread(vaporComponent, tile, air, cycle);
        // One that is awake stays so until its turn has shown that it has nothing to condense.
        var condensing = condensingCycles > 0 ? _condensationSystem.Condense(gridUid, tile.GridIndices, air, condensingCycles) : awake;
        if (!awake && !condensing)
            return;

        vaporComponent.Handled.Add(tile.GridIndices);
        if (FadeTraces(air) || unsettled || condensing)
        {
            vaporComponent.Awake.Add(tile);
            return;
        }

        vaporComponent.Awake.Remove(tile);
        if (air.Fluid != null)
            vaporComponent.Resting.Add(tile.GridIndices);
    }

    /// <summary>
    ///     Fades what is too little of a reagent for a solution to hold, which nobody could breathe in or clean up.
    ///         Slowly, so that a leak of less than that at a time still builds up.
    /// </summary>
    /// <returns>Whether any is left to fade.</returns>
    private bool FadeTraces(GasMixture air)
    {
        if (air.Fluid is not { } fluid || !(_traceSeconds > 0f))
            return false;

        var traceUnits = (float)FixedPoint2.Epsilon;
        var fading = fluid.Reagents.FadeVaporTraces(traceUnits, traceUnits * _atmosphereSystem.RealAtmosTime() / _traceSeconds, _propertiesSystem);
        if (fluid.IsEmpty)
            air.Fluid = null;

        return fading;
    }

    /// <returns>Whether the tile is still uneven with a neighbour.</returns>
    private bool Spread(KsTileVaporComponent vaporComponent, TileAtmosphere tile, GasMixture air, int cycle)
    {
        tile.KsVaporCycle = cycle;
        // As LINDA divides: every neighbour gets a share, and one stays.
        var divisor = BitOperations.PopCount((uint)tile.AdjacentBits) + 1;
        var unsettled = false;

        foreach (var other in tile.AdjacentTiles)
        {
            if (other?.Air is not { } otherAir || other.KsVaporCycle == cycle && !otherAir.Immutable)
                continue;

            if (!Share(air, otherAir, divisor))
                continue;

            unsettled = true;
            if (!otherAir.Immutable)
                vaporComponent.Awake.Add(other);
        }

        return unsettled;
    }

    private bool Share(GasMixture air, GasMixture otherAir, float divisor)
    {
        if ((air.Fluid ?? otherAir.Fluid) == null)
            return false;

        // At most one of the two is dry.
        var fluid = air.Fluid ?? _dryFluid;
        var otherFluid = otherAir.Immutable ? null : otherAir.Fluid ?? _dryFluid;

        var movesHeat = MathF.Abs(air.Temperature - otherAir.Temperature) > Atmospherics.MinimumTemperatureDeltaToConsider;
        var heatCapacity = movesHeat ? _atmosphereSystem.GetHeatCapacity(air, applyScaling: false) : 0f;
        var otherHeatCapacity = movesHeat ? _atmosphereSystem.GetHeatCapacity(otherAir, applyScaling: false) : 0f;
        var share = KsFluidReagentTable.ShareVapor(fluid.Reagents, otherFluid?.Reagents, divisor,
            _minimumMoles, _settledRatio, movesHeat ? _propertiesSystem : null);

        if (movesHeat)
        {
            var temperature = air.Temperature;
            air.Temperature = Mix(temperature, heatCapacity - share.HeatCapacityToSecond, otherAir.Temperature, share.HeatCapacityToFirst);
            otherAir.Temperature = Mix(otherAir.Temperature, otherHeatCapacity - share.HeatCapacityToFirst, temperature, share.HeatCapacityToSecond);
        }

        air.Fluid = KeepIfWet(fluid);
        if (otherFluid != null)
            otherAir.Fluid = KeepIfWet(otherFluid);

        return share.Unsettled;
    }

    /// <returns>What a tile that shared <paramref name="fluid"/> holds from now on.</returns>
    private KsFluidMixture? KeepIfWet(KsFluidMixture fluid)
    {
        if (fluid.IsEmpty)
            return null;

        if (!ReferenceEquals(fluid, _dryFluid))
            return fluid;

        var kept = _dryFluid.Clone();
        _dryFluid.Clear();
        return kept;
    }

    private static float Mix(float temperature, float heatCapacity, float addedTemperature, float addedHeatCapacity)
    {
        return addedHeatCapacity > 0f
            ? (MathF.Max(heatCapacity, 0f) * temperature + addedHeatCapacity * addedTemperature) / (MathF.Max(heatCapacity, 0f) + addedHeatCapacity)
            : temperature;
    }
}
