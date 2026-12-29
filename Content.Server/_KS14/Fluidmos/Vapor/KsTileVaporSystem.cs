using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared._KS14.Fluidmos.Vapor;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.FixedPoint;
using Robust.Shared.Configuration;
using Robust.Shared.Utility;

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
    ///     Tiles outlive the component, and would never wake again if they were still marked as being in its lists.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsTileVaporComponent> entity, ref ComponentShutdown args)
    {
        Clear(entity.Comp.Awake);
        Clear(entity.Comp.Resting);
        Clear(entity.Comp.Handled);
        return;

        static void Clear(List<TileAtmosphere> tiles)
        {
            foreach (var tile in tiles)
            {
                tile.KsVaporLists = KsTileVaporLists.None;
            }

            tiles.Clear();
        }
    }

    /// <summary>
    ///     Has a tile holding vapor share it from the next cycle on.
    /// </summary>
    public void Wake(EntityUid gridUid, TileAtmosphere tile)
    {
        if (Enabled && (tile.KsVaporLists & KsTileVaporLists.Awake) == 0 && !TerminatingOrDeleted(gridUid))
            Wake(EnsureComp<KsTileVaporComponent>(gridUid), tile);
    }

    private static void Wake(KsTileVaporComponent vaporComponent, TileAtmosphere tile)
    {
        Add(vaporComponent.Awake, tile, KsTileVaporLists.Awake);
    }

    private static void Add(List<TileAtmosphere> tiles, TileAtmosphere tile, KsTileVaporLists list)
    {
        if ((tile.KsVaporLists & list) != 0)
            return;

        tile.KsVaporLists |= list;
        tiles.Add(tile);
    }

    /// <summary>
    ///     Whether a cycle was cut short by atmos's time budget and has tiles left.
    /// </summary>
    public bool IsMidCycle(EntityUid gridUid)
    {
        return _vaporQuery.TryComp(gridUid, out var vaporComponent) && HasTilesLeft(vaporComponent);
    }

    private static bool HasTilesLeft(KsTileVaporComponent vaporComponent)
    {
        return vaporComponent.RestingLeft > 0 || vaporComponent.AwakeNext < vaporComponent.AwakeCount;
    }

    /// <summary>
    ///     Takes stock of the tiles for a cycle, for <see cref="Continue"/> to go through.
    /// </summary>
    public void StartCycle(EntityUid gridUid)
    {
        if (!_vaporQuery.TryComp(gridUid, out var vaporComponent))
            return;

        // Resting tiles take turns, so that each is looked at about once an interval.
        var period = _condensationSystem.GetPeriod();
        vaporComponent.RestingLeft = (vaporComponent.Resting.Count + period - 1) / period;
        vaporComponent.AwakeCount = vaporComponent.Awake.Count;
        vaporComponent.AwakeNext = 0;
        vaporComponent.AwakeKept = 0;
    }

    /// <summary>
    ///     Spreads and condenses the vapor of up to <paramref name="tiles"/> tiles.
    /// </summary>
    /// <returns>Whether the cycle is done.</returns>
    public bool Continue(EntityUid gridUid, int cycle, int tiles)
    {
        if (!_vaporQuery.TryComp(gridUid, out var vaporComponent) || !_gridAtmosphereQuery.TryComp(gridUid, out var gridAtmosphereComponent))
            return true;

        // The resting first: one that woke since is dropped before it can be back to rest, and be in the list twice.
        var period = _condensationSystem.GetPeriod();
        while (tiles > 0 && vaporComponent.RestingLeft > 0)
        {
            tiles--;
            vaporComponent.RestingLeft--;
            HandleResting((gridUid, vaporComponent, gridAtmosphereComponent));
        }

        while (tiles-- > 0 && vaporComponent.AwakeNext < vaporComponent.AwakeCount)
        {
            var tile = vaporComponent.Awake[vaporComponent.AwakeNext++];
            var condensingCycles = KsTileVaporCondensationSystem.IsDue(tile.GridIndices, cycle, period) ? period : 0;
            Add(vaporComponent.Handled, tile, KsTileVaporLists.Handled);
            if (HandleAwake((gridUid, vaporComponent, gridAtmosphereComponent), tile, cycle, condensingCycles))
                vaporComponent.Awake[vaporComponent.AwakeKept++] = tile;
            else
                tile.KsVaporLists &= ~KsTileVaporLists.Awake;
        }

        if (HasTilesLeft(vaporComponent))
            return false;

        vaporComponent.Awake.RemoveRange(vaporComponent.AwakeKept, vaporComponent.AwakeCount - vaporComponent.AwakeKept);
        vaporComponent.AwakeCount = vaporComponent.AwakeNext = vaporComponent.AwakeKept = 0;
        return true;
    }

    /// <summary>
    ///     Looks at the next resting tile, and wakes it if it has something to condense, which it does when its turn comes.
    /// </summary>
    private void HandleResting(Entity<KsTileVaporComponent, GridAtmosphereComponent> grid)
    {
        var resting = grid.Comp1.Resting;
        if (grid.Comp1.RestingNext >= resting.Count)
            grid.Comp1.RestingNext = 0;

        if (resting.Count == 0)
            return;

        var tile = resting[grid.Comp1.RestingNext];
        // Atmos may have given its position another tile.
        if ((tile.KsVaporLists & KsTileVaporLists.Awake) == 0 && _atmosphereSystem.KsGetVaporTile(grid.Comp2, tile.GridIndices) == tile)
        {
            if (!_condensationSystem.MayCondense(grid.Owner, tile.GridIndices, tile.Air!))
            {
                grid.Comp1.RestingNext++;
                return;
            }

            Add(grid.Comp1.Handled, tile, KsTileVaporLists.Handled);
            Wake(grid.Comp1, tile);
        }

        tile.KsVaporLists &= ~KsTileVaporLists.Resting;
        resting.RemoveSwap(grid.Comp1.RestingNext);
    }

    /// <param name="condensingCycles">Cycles to condense for, or 0 if it isn't the tile's turn.</param>
    /// <returns>Whether the tile stays awake.</returns>
    private bool HandleAwake(Entity<KsTileVaporComponent, GridAtmosphereComponent> grid, TileAtmosphere tile, int cycle, int condensingCycles)
    {
        if (tile.Air is not { Fluid: not null, Immutable: false } air)
            return false;

        // Atmos may have given its position another tile. Once a turn is often enough to find out.
        if (condensingCycles > 0 && _atmosphereSystem.KsGetTile(grid.Comp2, tile.GridIndices) != tile)
            return false;

        var unsettled = Spread(grid.Comp1, tile, air, cycle);
        // It stays awake until its turn has shown that it has nothing to condense.
        var condensing = condensingCycles == 0 || _condensationSystem.TryQueue(grid.Owner, tile.GridIndices, air, condensingCycles);
        if (FadeTraces(air) || unsettled || condensing)
            return true;

        if (air.Fluid != null)
            Add(grid.Comp1.Resting, tile, KsTileVaporLists.Resting);

        return false;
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
                Wake(vaporComponent, other);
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
