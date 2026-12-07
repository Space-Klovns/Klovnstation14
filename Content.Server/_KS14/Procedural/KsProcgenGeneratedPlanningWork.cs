using System.Linq;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

/// <summary>Nonrefundable reported procedural preparation work across procedural candidates, residual blobs and native attempts.</summary>
internal sealed class KsProcgenGeneratedPlanningWork
{
    private readonly KsProcgenOwnedPlanBudgets _planning;
    private readonly KsProcgenOwnedStageBudgets _placement;
    private int _expanded, _furnishing, _orders, _merges, _seams, _fixtures, _configurations, _layouts;
    private int _terrain, _images, _placements, _subdivision;
    private int _gasWork, _electricalWork;
    internal int RemainingElectricalWork => Math.Max(0, _placement.MaximumElectricalWork - _electricalWork);
    internal bool SpendElectrical(int amount = 1)
    {
        if (amount < 0 || amount > RemainingElectricalWork) return false;
        _electricalWork += amount; return true;
    }
    internal int RemainingGasWork => Math.Max(0, 1_000_000 - _gasWork);
    internal bool SpendGas(int amount = 1)
    {
        if (amount < 0 || amount > RemainingGasWork) return false;
        _gasWork += amount; return true;
    }

    internal KsProcgenGeneratedPlanningWork(KsProcgenOwnedPlanBudgets planning, KsProcgenOwnedStageBudgets placement)
    {
        _planning = planning with { AlternativeMaximumRoomCells = Array.AsReadOnly(planning.AlternativeMaximumRoomCells.ToArray()) };
        _placement = placement;
    }

    internal KsProcgenOwnedPlanBudgets RemainingPlanning => _planning with
    {
        MaximumReportedGraphExpansions = Math.Max(0, _planning.MaximumReportedGraphExpansions - _expanded),
        MaximumFurnishingProbes = Math.Max(0, _planning.MaximumFurnishingProbes - _furnishing),
        MaximumOrderProbes = Math.Max(0, _planning.MaximumOrderProbes - _orders),
        MaximumPartitionMerges = Math.Max(0, _planning.MaximumPartitionMerges - _merges),
        MaximumPartitionSeamProbes = Math.Max(0, _planning.MaximumPartitionSeamProbes - _seams),
        MaximumSubdivisionProbes = Math.Max(0, _planning.MaximumSubdivisionProbes - _subdivision),
        MaximumLightingFixtures = Math.Max(0, _planning.MaximumLightingFixtures - _fixtures),
        MaximumConfigurationProbes = Math.Max(0, _planning.MaximumConfigurationProbes - _configurations),
        MaximumLayoutProbes = Math.Max(0, _planning.MaximumLayoutProbes - _layouts),
    };

    internal KsProcgenOwnedStageBudgets RemainingPlacement => _placement with
    {
        MaximumTerrainCells = Math.Max(0, _placement.MaximumTerrainCells - _terrain),
        MaximumPrototypeImageCharacters = Math.Max(0, _placement.MaximumPrototypeImageCharacters - _images),
        MaximumPlacementWork = Math.Max(0, _placement.MaximumPlacementWork - _placements),
        MaximumElectricalWork = RemainingElectricalWork,
    };

    internal void Charge(KsProcgenOwnedStageSystem.PreparedScene? prepared, KsProcgenOwnedStageResult? failure)
    {
        if ((prepared?.Planning ?? failure?.Proposal) is { } report)
            ChargePlanning(report);
        if (prepared != null)
            ChargePlacement(prepared.TerrainCells, prepared.ImageCharacters, prepared.PlacementWork);
    }

    internal void ChargePlanning(KsProcgenOwnedInteriorResult report)
    {
        _expanded += report.ExpandedCells; _furnishing += report.FurnishingProbes; _orders += report.OrderProbes;
        _merges += report.PartitionMerges; _seams += report.PartitionSeamProbes; _fixtures += report.FixtureSelections;
        _subdivision += report.SubdivisionProbes;
        _configurations += report.ConfigurationProbes; _layouts += report.LayoutProbes;
    }

    internal void ChargePlacement(int terrain, int images, int placements)
    {
        _terrain += terrain; _images += images; _placements += placements;
    }
}
