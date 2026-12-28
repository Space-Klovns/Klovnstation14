using Content.Server._KS14.Atmos.FoamBlanket;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._KS14.Fluidmos.Ice;
using Content.Shared._KS14.Temperature;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;

namespace Content.Server._KS14.Fluidmos.Ice;

/// <summary>
///     The heat ice sheets exchange with the air and the puddle on their tiles, once per puddle heat pass, followed by
///         their phase changes.
/// </summary>
public sealed partial class KsIceSheetHeatSystem : EntitySystem
{
    [Dependency] private Content.Server._KS14.Atmos.KsAirHeatExchangeSystem _airHeatExchangeSystem = default!;
    [Dependency] private KsFluidDissipationSystem _fluidDissipationSystem = default!;
    [Dependency] private KsFoamBlanketSystem _foamBlanketSystem = default!;
    [Dependency] private KsIceSheetPhaseSystem _iceSheetPhaseSystem = default!;
    [Dependency] private KsIceSheetSystem _iceSheetSystem = default!;
    [Dependency] private PuddleSystem _puddleSystem = default!;
    [Dependency] private SharedSolutionContainerSystem _solutionContainerSystem = default!;

    /// <summary>
    ///     Thermal conductance between a sheet and a puddle on the same tile, in W/K: high, as they are in contact.
    /// </summary>
    private const float PuddleConductance = 60f;

    /// <summary>
    ///     Heat to put into solutions, gathered while walking the cache and applied after it.
    /// </summary>
    private readonly List<(Entity<SolutionComponent> Solution, float Heat)> _pendingHeat = new();

    /// <summary>
    ///     The sheets walked this pass, where they lie, and how many units each is to lose to dissipation.
    /// </summary>
    private readonly List<(Entity<KsIceSheetComponent> Sheet, EntityUid GridUid, Vector2i Indices, float DissipatedUnits)> _sheets = new();

    /// <summary>
    ///     One pass of the ice sheets' heat exchange and phase changes, from <see cref="PuddleSystem"/>'s air heat
    ///         exchange, after it has finished with the puddles.
    /// </summary>
    public void UpdateHeatExchange(float deltaTime, float conductance, float referenceVolume)
    {
        var sheetsByGrid = _iceSheetSystem.Sheets;
        if (sheetsByGrid.Count == 0 || deltaTime <= 0f)
            return;

        _pendingHeat.Clear();
        _sheets.Clear();

        foreach (var (gridUid, tiles) in sheetsByGrid)
        {
            foreach (var (indices, sheet) in tiles)
            {
                var dissipationRate = ExchangeHeat(sheet, gridUid, indices, deltaTime, conductance, referenceVolume);
                _sheets.Add((sheet, gridUid, indices, dissipationRate * deltaTime));
            }
        }

        foreach (var (solutionEntity, heat) in _pendingHeat)
        {
            if (!TerminatingOrDeleted(solutionEntity.Owner))
                _solutionContainerSystem.AddThermalEnergy(solutionEntity, heat);
        }

        _pendingHeat.Clear();

        // The cache is no longer being walked, so melting may spill and empty sheets may go.
        foreach (var (sheet, gridUid, indices, dissipatedUnits) in _sheets)
        {
            if (!TerminatingOrDeleted(sheet.Owner))
                _iceSheetPhaseSystem.StepPhases(sheet, gridUid, indices, deltaTime, referenceVolume, dissipatedUnits);
        }

        _sheets.Clear();
    }

    /// <returns>
    ///     Units per second the sheet dissipates where it lies (<see cref="KsFluidDissipationSystem.GetRate"/>), from the
    ///         same read of its tile's air.
    /// </returns>
    private float ExchangeHeat(
        Entity<KsIceSheetComponent> sheet,
        EntityUid gridUid,
        Vector2i indices,
        float deltaTime,
        float conductance,
        float referenceVolume)
    {
        if (!_solutionContainerSystem.TryGetSolution(sheet.Owner, KsIceSheetComponent.SolutionName, out var solutionEntity, out var solution) ||
            solution.Volume <= FixedPoint2.Zero)
            return 0f;

        var iceCapacity = solution.GetHeatCapacity(ProtoMan);
        if (iceCapacity <= 0f)
            return 0f;

        var iceTemperature = solution.Temperature;
        var iceHeat = 0f;

        // Its air and its puddle each work with a share of its capacity, split between those it has: both start from the
        //     sheet's temperature and are applied together, so with the whole capacity in each, a thin sheet between a
        //     colder air and puddle would be carried past both.
        var hasPuddle = _puddleSystem.TryGetCachedPuddle(gridUid, indices, out var puddle) &&
                        puddle.Comp.Solution is { } contactSolution &&
                        contactSolution.Comp.Solution.Volume > FixedPoint2.Zero;
        var contacts = (_airHeatExchangeSystem.HasAir(gridUid, indices) ? 1 : 0) + (hasPuddle ? 1 : 0);
        var contactCapacity = iceCapacity / Math.Max(contacts, 1);

        var coverage = MathF.Min(1f, (float)solution.Volume / referenceVolume);
        iceHeat += _airHeatExchangeSystem.ExchangeWithTile(gridUid,
            indices,
            contactCapacity,
            iceTemperature,
            conductance * coverage,
            radiatingArea: coverage,
            deltaTime,
            out var mixture);

        // In contact with the puddle on the same tile.
        if (hasPuddle && puddle.Comp.Solution is { } puddleSolution)
        {
            var puddleCapacity = puddleSolution.Comp.Solution.GetHeatCapacity(ProtoMan);
            if (puddleCapacity > 0f)
            {
                var heat = KsThermalTransfer.ExchangeQuery(contactCapacity, iceTemperature, puddleCapacity,
                    puddleSolution.Comp.Solution.Temperature, PuddleConductance, deltaTime);
                iceHeat += heat;
                _pendingHeat.Add((puddleSolution, -heat));
            }
        }

        if (iceHeat != 0f)
            _pendingHeat.Add((solutionEntity.Value, iceHeat));

        // Nothing dissipates from under a foam blanket, as for the puddle beside it.
        if (_foamBlanketSystem.TryGetBlanket(gridUid, indices, out _))
            return 0f;

        return _fluidDissipationSystem.GetRate(mixture);
    }
}
