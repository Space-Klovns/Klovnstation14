using Content.Server.Atmos.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._KS14.TileEffects;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Destructible;
using Content.Shared.FixedPoint;
using Content.Shared.Maps;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Fluidmos;

/// <summary>
///     Where fluid meets a tile. Tile air can hold vapor but never liquid or solid, so every route from a device into a
///         tile goes through <see cref="ReleaseToTile"/> first, which leaves the vapor to go with the gas. Siphoning
///         devices draw puddles, and scrubbers real smoke, back in through <see cref="AbsorbFromTile"/>.
/// </summary>
public sealed partial class KsFluidmosTileSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private KsFluidmosPropertiesSystem _propertiesSystem = default!;
    [Dependency] private Ice.KsIceSheetSystem _iceSheetSystem = default!;
    [Dependency] private PuddleSystem _puddleSystem = default!;
    [Dependency] private Vapor.KsTileVaporSystem _tileVaporSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedSolutionContainerSystem _solutionContainerSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<SmokeComponent> _smokeQuery = default!;

    /// <summary>
    ///     Spills queued from places that must not spawn, drained in <see cref="Update"/>.
    /// </summary>
    private readonly List<PendingSpill> _pendingSpills = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_pendingSpills.Count == 0)
            return;

        // Spilling can raise events that queue more; those wait for the next tick.
        var count = _pendingSpills.Count;
        for (var i = 0; i < count; i++)
        {
            Spill(_pendingSpills[i]);
        }

        _pendingSpills.RemoveRange(0, count);
    }

    /// <summary>
    ///     Detaches the liquid and solid from a mixture a device is about to merge into its tile: liquid becomes a puddle,
    ///         once the device has buffered enough of it, and solid an ice sheet. The gas and all the vapor are left for the
    ///         caller to merge, so vapor goes wherever the gas does.
    /// </summary>
    public void ReleaseToTile(EntityUid deviceUid, GasMixture released)
    {
        if (released.Fluid is not { CondensedUnits: > 0f } fluid)
            return;

        // Vapor stays with the gas; what is left in the table is the liquid and solid.
        var vapor = fluid.RemoveRatio(1f, includeLiquid: false);
        released.Fluid = vapor.IsEmpty ? null : vapor;

        var bufferComponent = EnsureComp<KsFluidmosTileBufferComponent>(deviceUid);
        if (bufferComponent.Remainder is { } remainder)
        {
            fluid.Add(remainder);
            bufferComponent.Remainder = null;
        }

        var coordinates = Transform(deviceUid).Coordinates;
        TakeCondensed(coordinates, fluid, released.Temperature, bufferComponent.Liquid);

        // What fell short of a solution's 0.01u, kept for the next release.
        if (!fluid.IsEmpty)
            bufferComponent.Remainder = fluid;

        if (bufferComponent.Liquid.Volume >= FixedPoint2.New(KsFluidmos.SpillThresholdUnits))
            Spill(new PendingSpill(coordinates, SplitAll(bufferComponent.Liquid)));
    }

    /// <summary>
    ///     Puts everything a device releases into the air around it: gas and vapor into <paramref name="air"/>, and liquid
    ///         and solid onto the tile through <see cref="ReleaseToTile"/> unless that air can hold them (a gas tank's, say).
    /// </summary>
    /// <param name="air">The air to release into, or null with none, where only the liquid and solid stay.</param>
    public void MergeIntoAir(EntityUid deviceUid, GasMixture? air, GasMixture released)
    {
        if (air is not { FluidCapable: true })
            ReleaseToTile(deviceUid, released);

        if (air != null)
            _atmosphereSystem.Merge(air, released);
    }

    /// <summary>
    ///     Whether a spill stays on a tile, rather than falling into space: ask before taking anything out of its air.
    /// </summary>
    public bool CanHoldPuddle(EntityUid gridUid, Vector2i indices)
    {
        return _gridQuery.TryComp(gridUid, out var gridComponent)
            && _mapSystem.TryGetTileRef(gridUid, gridComponent, indices, out var tileRef)
            && !tileRef.Tile.IsEmpty
            && !_turfSystem.IsSpace(tileRef);
    }

    /// <summary>
    ///     Queues what condensed out of a tile's air to spill onto the tile's puddle on the next update, outside atmos
    ///         processing.
    /// </summary>
    public void QueueCondensate(EntityUid gridUid, Vector2i indices, Solution liquid)
    {
        if (_gridQuery.TryComp(gridUid, out var gridComponent))
            _pendingSpills.Add(new PendingSpill(_mapSystem.GridTileToLocal(gridUid, gridComponent, indices), liquid));
    }

    /// <summary>
    ///     Queues a mixture's fluid to spill at <paramref name="coordinates"/> on the next update, for callers that must
    ///         not spawn, such as something being destroyed. Its vapor goes into the air there.
    /// </summary>
    public void QueueSpill(EntityCoordinates coordinates, KsFluidMixture fluid, float temperature)
    {
        if (fluid.IsEmpty)
            return;

        var vapor = fluid.RemoveRatio(1f, includeLiquid: false);
        var liquid = new Solution();
        TakeCondensed(coordinates, fluid, temperature, liquid);
        _pendingSpills.Add(new PendingSpill(coordinates, liquid, vapor, temperature));
    }

    /// <summary>
    ///     Draws a device's tile fluid into <paramref name="destination"/>: <paramref name="fraction"/> of the tile's
    ///         smoke (a grenade's, say) when <paramref name="smoke"/>, and up to <paramref name="puddleUnits"/> of its
    ///         puddle. The vapor in the tile's air comes along with the air instead.
    /// </summary>
    public void AbsorbFromTile(EntityUid deviceUid, GasMixture destination, float fraction, bool smoke, float puddleUnits)
    {
        if (!destination.FluidCapable || fraction <= 0f && puddleUnits <= 0f)
            return;

        var transformComponent = Transform(deviceUid);
        if (transformComponent.GridUid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var gridComponent))
            return;

        var indices = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);

        if (smoke && fraction > 0f && TryGetSmoke((gridUid, gridComponent), indices, out var smokeSolution))
        {
            var taken = _solutionContainerSystem.SplitSolution(smokeSolution,
                FixedPoint2.New((float)smokeSolution.Comp.Solution.Volume * MathF.Min(fraction, 1f)));
            InjectSolution(destination, taken);
        }

        if (puddleUnits > 0f &&
            _puddleSystem.TryGetCachedPuddle(gridUid, indices, out var puddle) &&
            puddle.Comp.Solution is { } puddleSolution)
        {
            var taken = _solutionContainerSystem.SplitSolution(puddleSolution, FixedPoint2.New(puddleUnits));
            InjectSolution(destination, taken);
        }
    }

    /// <summary>
    ///     Adds a solution to a mixture as liquid, merging the temperature by heat capacity.
    /// </summary>
    public void InjectSolution(GasMixture mixture, Solution solution)
    {
        if (solution.Volume <= FixedPoint2.Zero || mixture.Immutable)
            return;

        if (!mixture.FluidCapable)
        {
            Log.Error("Tried to inject a solution into a mixture that cannot hold fluid.");
            return;
        }

        var mixtureHeatCapacity = _atmosphereSystem.GetHeatCapacity(mixture, applyScaling: false);
        var solutionHeatCapacity = solution.GetHeatCapacity(ProtoMan);
        var totalHeatCapacity = mixtureHeatCapacity + solutionHeatCapacity;

        mixture.Fluid ??= new KsFluidMixture();
        mixture.Fluid.AddSolution(solution);

        if (totalHeatCapacity > 0f)
            mixture.Temperature = (mixtureHeatCapacity * mixture.Temperature + solutionHeatCapacity * solution.Temperature) / totalHeatCapacity;
    }

    /// <summary>
    ///     Puts vapor a puddle boiled off (<c>BoilTileEffect</c>'s vapor mode) into its tile's air.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnBoiledToVapor(ref KsTileEffectVaporEvent args)
    {
        if (args.Units <= 0f)
            return;

        var key = KsFluidReagentKey.From(args.Reagent);
        var vapor = new KsFluidMixture(capacity: 1);
        vapor.SetAmount(key, new KsFluidAmount(0f, 0f, args.Units * _propertiesSystem.GetMolesPerUnit(key.Prototype)));
        args.Handled = _tileVaporSystem.ReleaseVapor(args.GridUid, Transform(args.GridUid).MapUid, args.Tile, vapor, args.Temperature);
    }

    /// <summary>
    ///     Flushes a destroyed device's buffer while it still stands. Only destruction flushes it: a device deleted any
    ///         other way, by an admin say, takes its buffer with it, as anything deleted takes its contents.
    /// </summary>
    /// <remarks>
    ///     A uid and component rather than an <see cref="Entity{T}"/>: <see cref="DestructionEventArgs"/> is raised by
    ///         value, which only that form of handler takes.
    /// </remarks>
    [SubscribeLocalEvent]
    private void OnBufferDestroyed(EntityUid uid, KsFluidmosTileBufferComponent component, DestructionEventArgs args)
    {
        FlushBuffer((uid, component));
    }

    /// <summary>
    ///     Flushes the buffer of a device that keeps standing, with only its buffer removed.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnBufferShutdown(Entity<KsFluidmosTileBufferComponent> entity, ref ComponentShutdown args)
    {
        if (!Terminating(entity.Owner))
            FlushBuffer(entity);
    }

    private void FlushBuffer(Entity<KsFluidmosTileBufferComponent> entity)
    {
        // The sub-0.01u remainder joins the buffer, where it may tip a reagent over a solution's precision.
        if (entity.Comp.Remainder is { } remainder)
        {
            entity.Comp.Remainder = null;
            TakeCondensed(Transform(entity).Coordinates, remainder, entity.Comp.Liquid.Temperature, entity.Comp.Liquid);
        }

        // Both can run mid-deletion, so the spill waits for the next update.
        if (entity.Comp.Liquid.Volume > FixedPoint2.Zero)
            _pendingSpills.Add(new PendingSpill(Transform(entity).Coordinates, SplitAll(entity.Comp.Liquid)));
    }

    /// <summary>
    ///     Moves the liquid of <paramref name="fluid"/> into <paramref name="liquid"/>, and its solid onto the ice sheet at
    ///         <paramref name="coordinates"/>.
    /// </summary>
    private void TakeCondensed(EntityCoordinates coordinates, KsFluidMixture fluid, float temperature, Solution liquid)
    {
        // Each phase only when there is some, as most releases hold one.
        if (fluid.LiquidUnits > 0f)
        {
            var condensed = fluid.TakeLiquidAsSolution(fluid.LiquidUnits);
            condensed.Temperature = temperature;
            liquid.AddSolution(condensed, ProtoMan);
        }

        if (fluid.SolidUnits > 0f)
        {
            var solid = fluid.TakeSolidAsSolution();
            solid.Temperature = temperature;
            _iceSheetSystem.AddIce(coordinates, solid);
        }
    }

    private static Solution SplitAll(Solution solution)
    {
        var all = solution.SplitSolution(solution.Volume);
        all.Temperature = solution.Temperature;
        return all;
    }

    private void Spill(in PendingSpill spill)
    {
        if (!spill.Coordinates.IsValid(EntityManager))
            return;

        if (spill.Liquid.Volume > FixedPoint2.Zero)
            _puddleSystem.TrySpillAt(spill.Coordinates, spill.Liquid, out _, sound: false);

        if (spill.Vapor is not { IsEmpty: false } vapor)
            return;

        var gridUid = _transformSystem.GetGrid(spill.Coordinates);
        var indices = _gridQuery.TryComp(gridUid, out var gridComponent)
            ? _mapSystem.TileIndicesFor(gridUid.Value, gridComponent, spill.Coordinates)
            : Vector2i.Zero;
        _tileVaporSystem.ReleaseVapor(gridUid, _transformSystem.GetMap(spill.Coordinates), indices, vapor, spill.VaporTemperature);
    }

    private bool TryGetSmoke(Entity<MapGridComponent> grid, Vector2i indices, out Entity<SolutionComponent> smokeSolution)
    {
        var enumerator = _mapSystem.GetAnchoredEntitiesEnumerator(grid, grid.Comp, indices);
        while (enumerator.MoveNext(out var anchoredUid))
        {
            if (!_smokeQuery.HasComp(anchoredUid.Value) ||
                !_solutionContainerSystem.TryGetSolution(anchoredUid.Value, SmokeComponent.SolutionName, out var solutionEntity))
                continue;

            smokeSolution = solutionEntity.Value;
            return true;
        }

        smokeSolution = default;
        return false;
    }

    /// <param name="VaporTemperature">In kelvin; the liquid has its own.</param>
    private readonly record struct PendingSpill(EntityCoordinates Coordinates, Solution Liquid, KsFluidMixture? Vapor = null, float VaporTemperature = 0f);
}
