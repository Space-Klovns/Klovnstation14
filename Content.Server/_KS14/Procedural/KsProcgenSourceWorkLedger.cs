using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

internal enum KsProcgenSourceWorkKind : byte
{
    EligibilityOrientations, EligibilityMembers, RoomInstances, TerrainTiles, SourceTileProbes,
    ImageCharacters, Allocations, ReferenceReadback, SceneScans, FixturePairs, NativeExpandedCells,
    FloorProbes, WitnessSteps, RouteExpandedCells, RoutePassageSteps, CleanupSteps,
    PackingGeometryWork, HostedPowerScenarioWork, HostedLightSamplingWork, HostedGasObservationWork,
}

/// <summary>
/// Cumulative native source work across attempts, including operations that return no plan/stage.
/// Ordinary work is charged before execution. Allocations are observed after UID creation and
/// may exceed their limit through callbacks; that overrun stays visible and is never refunded.
/// </summary>
internal sealed class KsProcgenSourceWorkLedger
{
    private readonly int[] _limits;
    private readonly int[] _used = new int[Enum.GetValues<KsProcgenSourceWorkKind>().Length];
    private readonly Dictionary<KsProcgenPackingSearchSession, int> _packingGeometry = new(ReferenceEqualityComparer.Instance);
    internal bool AllocationOverrun => Used(KsProcgenSourceWorkKind.Allocations) > Limit(KsProcgenSourceWorkKind.Allocations);

    private KsProcgenSourceWorkLedger(int[] limits) => _limits = limits;

    internal static bool TryCreate(KsProcgenLayoutInstantiationBudgets preparation, int maximumAllocations,
        out KsProcgenSourceWorkLedger? ledger, KsProcgenSourceConnectivityBudgets? connectivity = null,
        int maximumHostedPowerScenarioWork = 0)
    {
        ledger = null; connectivity ??= new();
        if (preparation == null || preparation.Packing == null ||
            preparation.Packing.GeometryWorkVersion != KsProcgenPackingBudgets.CurrentGeometryWorkVersion ||
            preparation.Packing.MaxGeometryWork is < 0 or > 64_000_000 || preparation.MaximumEligibilityOrientationProbes is < 0 or > 4096 ||
            preparation.MaximumEligibilityMemberProbes is < 0 or > 65_536 || preparation.MaximumRoomInstances is < 0 or > 512 ||
            preparation.MaximumTerrainCells is < 0 or > 65_536 || preparation.MaximumSourceTileProbes is < 0 or > 1_048_576 ||
            preparation.MaximumCleanupSteps is < 0 or > 1_048_576 ||
            preparation.MaximumImageCharacters is < 0 or > 67_108_864 || preparation.MaximumReferenceReadbackWork is < 0 or > 4_194_304 ||
            maximumHostedPowerScenarioWork is < 0 or > KsProcgenPowerScenarioOptions.DefaultMaximumWork ||
            maximumAllocations is < 0 or > 16_384 || connectivity.MaximumScannedEntities is < 1 or > 131_072 ||
            connectivity.MaximumReferenceReadbackWork is < 0 or > 4_194_304 ||
            connectivity.MaximumFixturePairs is < 0 or > 65_536 || connectivity.MaximumExpandedCells is < 0 or > 65_536 ||
            connectivity.MaximumFloorProbes is < 0 or > 65_536 || connectivity.MaximumWitnessSteps is < 0 or > 262_144 ||
            connectivity.MaximumRouteExpandedCells is < 1 or > 1_000_000 || connectivity.MaximumRoutePassageSteps is < 0 or > 262_144)
            return false;
        ledger = new(new[] { preparation.MaximumEligibilityOrientationProbes, preparation.MaximumEligibilityMemberProbes,
            preparation.MaximumRoomInstances, preparation.MaximumTerrainCells, preparation.MaximumSourceTileProbes,
            preparation.MaximumImageCharacters, maximumAllocations, preparation.MaximumReferenceReadbackWork,
            connectivity.MaximumScannedEntities, connectivity.MaximumFixturePairs, connectivity.MaximumExpandedCells,
            connectivity.MaximumFloorProbes, connectivity.MaximumWitnessSteps, connectivity.MaximumRouteExpandedCells,
            connectivity.MaximumRoutePassageSteps, preparation.MaximumCleanupSteps, preparation.Packing.MaxGeometryWork,
            maximumHostedPowerScenarioWork, KsProcgenHostedLightingObservation.MaximumSamplingWork, 1_048_576 });
        return true;
    }

    internal int Limit(KsProcgenSourceWorkKind kind) => _limits[(int) kind];
    internal int Used(KsProcgenSourceWorkKind kind) => _used[(int) kind];
    internal int Remaining(KsProcgenSourceWorkKind kind) => Math.Max(0, Limit(kind) - Used(kind));

    internal bool Spend(KsProcgenSourceWorkKind kind, int amount = 1)
    {
        if (amount < 0 || amount > Remaining(kind)) return false;
        _used[(int) kind] += amount; return true;
    }

    internal bool ChargeExecuted(KsProcgenSourceWorkKind kind, int amount)
    {
        var index = (int) kind;
        if (amount < 0) { _used[index] = _limits[index]; return false; }
        _used[index] = (int) Math.Min(int.MaxValue, (long) _used[index] + amount);
        return _used[index] <= _limits[index];
    }

    internal bool ChargePackingGeometry(KsProcgenPackingSearchSession session)
    {
        var used = session.GeometryWork;
        if (!_packingGeometry.TryGetValue(session, out var previous) && _packingGeometry.Count >= 4096) return false;
        if (used < previous) return false;
        _packingGeometry[session] = used;
        return ChargeExecuted(KsProcgenSourceWorkKind.PackingGeometryWork, used - previous);
    }

    internal void ObserveAllocation()
    {
        var index = (int) KsProcgenSourceWorkKind.Allocations;
        if (_used[index] < int.MaxValue) _used[index]++;
    }
}
