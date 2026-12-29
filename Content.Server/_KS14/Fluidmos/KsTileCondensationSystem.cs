using Content.Server._KS14.Fluidmos.Vapor;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;
using Robust.Shared.Configuration;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._KS14.Fluidmos;

/// <summary>
///     Condenses vapor out of tile air into puddles, a few tiles a tick, as making and changing puddles is what costs here. Atmos
///         queues the tiles whose air is past saturation, by <see cref="KsCondensationReaction"/> for linked gas and
///         <see cref="KsTileVaporCondensationSystem"/> for the rest.
/// </summary>
/// <remarks>
///     A tile that has to wait condenses for all the time that passed when its turn comes. Until then its vapor is in its air
///         like any other: it goes along with a grid that splits, into a map save, and wherever the wind takes it.
/// </remarks>
public sealed partial class KsTileCondensationSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IRobustRandom _robustRandom = default!;
    [Dependency] private KsFluidmosPropertiesSystem _propertiesSystem = default!;
    [Dependency] private KsFluidmosTileSystem _tileSystem = default!;
    [Dependency] private KsTileVaporSystem _tileVaporSystem = default!;
    [Dependency] private KsTileVaporCondensationSystem _vaporCondensationSystem = default!;
    [Dependency] private PuddleSystem _puddleSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    /// <summary>
    ///     Longest time that counts, in seconds. Condensing takes minutes, so steps this long are still small ones.
    /// </summary>
    public const float MaxSeconds = 60f;

    /// <summary>
    ///     Least of a linked gas that condenses in an atmos cycle, for as long as that much is past saturation.
    /// </summary>
    public const float MinimumGasUnitsPerCycle = 0.01f;

    private int _tilesPerTick;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.AtmosTileCondensationTilesPerTick, value => _tilesPerTick = Math.Max(value, 1), invokeImmediately: true);
    }

    /// <summary>
    ///     Has a tile condense for <paramref name="seconds"/>, on top of what it still waits for, on one of the next ticks.
    /// </summary>
    /// <param name="gas">The linked gas to condense, or null for all of its unlinked vapor.</param>
    public void Queue(EntityUid gridUid, Vector2i indices, Gas? gas, float seconds)
    {
        if (TerminatingOrDeleted(gridUid))
            return;

        var condensationComponent = EnsureComp<KsTileCondensationComponent>(gridUid);
        var key = (indices, gas);
        if (!condensationComponent.Seconds.TryGetValue(key, out var waitingSeconds))
            condensationComponent.Waiting.Enqueue(key);

        condensationComponent.Seconds[key] = MathF.Min(waitingSeconds + seconds, MaxSeconds);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsTileCondensationComponent>();
        while (query.MoveNext(out var gridUid, out var condensationComponent))
        {
            CondenseWaiting((gridUid, condensationComponent), _tilesPerTick);
        }
    }

    private void CondenseWaiting(Entity<KsTileCondensationComponent> grid, int tiles)
    {
        while (tiles-- > 0 && grid.Comp.Waiting.TryDequeue(out var key))
        {
            grid.Comp.Seconds.Remove(key, out var seconds);
            // Vapor may have been switched off since.
            if (key.Gas == null && !_tileVaporSystem.Enabled)
                continue;

            if (_atmosphereSystem.GetGridTileMixture(grid.Owner, key.Tile) is not { Immutable: false } air || !_tileSystem.CanHoldPuddle(grid.Owner, key.Tile))
                continue;

            var liquid = key.Gas is { } gas
                ? CondenseGas(air, gas, seconds)
                : _vaporCondensationSystem.Condense(air, seconds);
            if (liquid != null)
                Spill(grid.Owner, key.Tile, liquid);
        }
    }

    /// <summary>
    ///     Condenses <paramref name="seconds"/> worth of a linked gas out of a tile's air.
    /// </summary>
    /// <returns>What condensed, or null if nothing did.</returns>
    private Solution? CondenseGas(GasMixture air, Gas gas, float seconds)
    {
        if (_propertiesSystem.ByGas[(int)gas] is not { } properties)
            return null;

        var temperature = air.Temperature;
        var heatCapacity = _atmosphereSystem.GetHeatCapacity(air, applyScaling: true);
        var turn = new KsTileCondensation.Turn(air, heatCapacity, seconds, MinimumGasUnitsPerCycle / _atmosphereSystem.RealAtmosTime());
        var units = Round(turn.GetUnits(properties, air.GetMoles(gas)));
        if (units <= FixedPoint2.Zero)
            return null;

        // The reverse of boiling: the liquid leaves with its sensible heat, and its latent heat stays in the air.
        var energy = heatCapacity * temperature - (float)units * properties.SpecificHeat * temperature + (float)units * properties.LatentHeat;
        air.AdjustMoles(gas, -(float)units * properties.MolesPerUnit);

        var heatCapacityAfter = _atmosphereSystem.GetHeatCapacity(air, applyScaling: true);
        if (heatCapacityAfter > Atmospherics.MinimumHeatCapacity)
            air.Temperature = MathF.Max(energy / heatCapacityAfter, Atmospherics.TCMB);

        return new Solution(properties.Id, units) { Temperature = temperature };
    }

    /// <summary>
    ///     To hundredths of a unit, the least a puddle can take: up as often as makes the average right, but never to more than
    ///         is there or its heat has room for, where it goes down. Always down, a rate of 0.019u a turn would come to 0.01u.
    /// </summary>
    public FixedPoint2 Round((float Units, float MaximumUnits) condensing)
    {
        var units = FixedPoint2.New(condensing.Units + _robustRandom.NextFloat() * (float)FixedPoint2.Epsilon);
        return (float)units <= condensing.MaximumUnits ? units : FixedPoint2.New(condensing.MaximumUnits);
    }

    private void Spill(EntityUid gridUid, Vector2i indices, Solution liquid)
    {
        if (!_gridQuery.TryComp(gridUid, out var gridComponent))
            return;

        _puddleSystem.TrySpillAt(_mapSystem.GetTileRef(gridUid, gridComponent, indices), liquid, out _, sound: false);
        // Atmos has to spread the heat it left in the air, or the tile would warm up on its own and stop.
        _atmosphereSystem.GetGridTileMixture(gridUid, indices, excite: true);
    }
}
