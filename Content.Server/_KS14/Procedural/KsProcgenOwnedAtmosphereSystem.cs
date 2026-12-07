using System.Linq;
using System.Threading;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Procedural;
using Content.Shared.Atmos;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Procedural;

/// <summary>Gas work inside the existing owned-stage initialization transaction.</summary>
public sealed partial class KsProcgenOwnedAtmosphereSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmosphere = default!;
    [Dependency] private KsProcgenStageOwnershipSystem _ownership = default!;
    [Dependency] private IGameTiming _timing = default!;
    private static readonly (Vector2i Offset, AtmosDirection Direction)[] Cardinal =
        [(new(0, 1), AtmosDirection.North), (new(0, -1), AtmosDirection.South),
         (new(1, 0), AtmosDirection.East), (new(-1, 0), AtmosDirection.West)];

    internal KsProcgenAtmosphereObservationPlan PrepareObservation(EntityUid grid, EntityUid map,
        KsProcgenRequestSnapshot request, KsProcgenGasBindingResult binding, KsProcgenInitialAtmosphereReceipt receipt,
        IReadOnlyList<Vector2i> terrain, int requiredTicks, KsProcgenSourceWorkLedger? nativeWork)
    {
        int? ReadCycle() => _atmosphere.KsTryGetProcgenAtmosphereCycle(grid, map, out var cycle) ? cycle : null;
        if (ReadCycle() is not { } initialCycle)
            return new(requiredTicks, 0, ReadCycle, () => null, "HostedGasSimulationUnavailable");

        var baseline = receipt.Cells.ToDictionary(state => state.Cell);
        var sampler = new KsProcgenAtmosphereDomainSampler(binding);
        // Charge the native read and both passes over the stable profile cells.
        var workPerCycle = (terrain.Count + 2 * sampler.ProfileCellCount) * (Atmospherics.TotalNumberOfGases + 8);
        return new(requiredTicks, initialCycle, ReadCycle, () =>
        {
            if (workPerCycle > int.MaxValue ||
                nativeWork?.Spend(KsProcgenSourceWorkKind.HostedGasObservationWork, (int) workPerCycle) != true)
                return "HostedGasObservationBudget";
            var readIssue = _atmosphere.KsReadProcgenRunningGas(grid, map, terrain, out var actual);
            if (readIssue != null)
                return readIssue;
            if (actual.Any(state => !baseline.TryGetValue(state.Cell, out var prior) ||
                    state.OwnedMixture != prior.OwnedMixture || state.OpenDirections != prior.OpenDirections ||
                    state.VolumeLiters != prior.VolumeLiters))
                return "HostedGasObservedTopologyDrift";
            sampler.Observe(actual);
            return ValidateRunningMixtures(request, binding, actual);
        }, DomainSampler: sampler);
    }

    internal string? InitializeOrVerify(KsProcgenOwnedStage stage, bool afterMapInitialization,
        out KsProcgenInitialAtmosphereReceipt? receipt)
    {
        receipt = null;
        if (stage.Gas == null) return null;
        return InitializeOrVerify(stage, stage.GridUid, stage.Request, stage.Gas, stage.InitialAtmosphere,
            stage.Scene.Tiles.Select(tile => tile.Cell).ToArray(), afterMapInitialization, out receipt);
    }

    /// <summary>Use the actual retained owner for a complete standalone or combined atmosphere.</summary>
    internal string? InitializeOrVerify(KsProcgenStageHandle stage, EntityUid gridUid, KsProcgenRequestSnapshot request,
        KsProcgenGasBindingResult binding, KsProcgenInitialAtmosphereReceipt? initialReceipt,
        IReadOnlyList<Vector2i> terrain, bool afterMapInitialization, out KsProcgenInitialAtmosphereReceipt? receipt)
    {
        receipt = null;
        if (!_ownership.Owns(stage)) return "OwnedGasStageNotOwned";
        if (initialReceipt != null)
        {
            if (initialReceipt.BindingHash != binding.BindingHash) return "OwnedGasBindingDrift";
            var readIssue = _atmosphere.KsReadProcgenGas(gridUid, terrain, out var existing);
            return readIssue ?? Validate(request, binding, existing, verifyMixtures: true, out _);
        }
        if (!afterMapInitialization)
            return stage.InitializationPhase == KsProcgenStageInitializationPhase.Uninitialized ? null : "OwnedGasReceiptMissing";
        var issue = _atmosphere.KsPrepareProcgenGas(gridUid, terrain, out var states);
        if (issue != null) return issue;
        return InitializePreparedMixtures(gridUid, request, binding, terrain, states, () => _ownership.Owns(stage),
            out receipt, out _);
    }

    internal string? InitializePreparedMixtures(EntityUid gridUid, KsProcgenRequestSnapshot request,
        KsProcgenGasBindingResult binding, IReadOnlyList<Vector2i> terrain, IReadOnlyList<KsProcgenAtmosCellState> states,
        Func<bool> ownsFrame, out KsProcgenInitialAtmosphereReceipt? receipt, out int writtenCells,
        bool scoped = false, CancellationToken cancellationToken = default)
    {
        receipt = null;
        writtenCells = 0;
        if (!ownsFrame()) return "OwnedGasStageNotOwned";
        var issue = Validate(request, binding, states, verifyMixtures: false, out var omissions, scoped: scoped);
        if (issue != null) return issue;
        var writes = new List<KsProcgenAtmosWrite>();
        var volumes = states.ToDictionary(state => state.Cell, state => state.VolumeLiters);
        foreach (var domain in binding.Domains)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (domain.NominalProfile is not { Mode: not KsProcgenAtmosphereMode.Preserve } profile ||
                omissions.Any(omission => omission.DomainId == domain.Id && omission.Code == "PreferredGasDomainLeaks")) continue;
            if (profile.Requirement == KsProcgenAtmosphereRequirement.Preferred && domain.Cells.Any(cell =>
                    !KsProcgenAtmosphereMixturePlanner.TryPlan(profile, volumes[cell], out _, out _)))
            {
                foreach (var demand in domain.Demands.Where(demand => demand.Profile.Mode != KsProcgenAtmosphereMode.Preserve))
                    omissions.Add(new(demand.AssignmentId, domain.Id, "PreferredGasMixtureUnrepresentable") { RoomId = demand.RoomId });
                continue;
            }
            writes.AddRange(domain.Cells.Select(cell => new KsProcgenAtmosWrite(cell, profile)));
        }
        var stagedBaseline = states;
        cancellationToken.ThrowIfCancellationRequested();
        issue = _atmosphere.KsWriteProcgenGas(gridUid, terrain, writes, out states);
        if (issue != null) return issue;
        if (!ownsFrame()) return "OwnedGasStageNotOwned";
        if (scoped)
        {
            var byCell = states.ToDictionary(state => state.Cell);
            var written = writes.Select(write => write.Cell).ToHashSet();
            foreach (var baseline in stagedBaseline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!byCell.TryGetValue(baseline.Cell, out var current) || current.OpenDirections != baseline.OpenDirections ||
                    current.OwnedMixture != baseline.OwnedMixture)
                    return "HostedGasTopologyDrift";
                if (!written.Contains(baseline.Cell) &&
                    ((current with { Gases = baseline.Gases }) != baseline || !current.Gases.SequenceEqual(baseline.Gases)))
                    return "HostedProtectedGasDrift";
            }
        }
        issue = Validate(request, binding, states, verifyMixtures: true, out var observedOmissions, scoped: scoped);
        if (issue != null) return issue;
        var observed = states.ToDictionary(state => state.Cell);
        writtenCells = writes.Count(write => MatchesProfile(observed[write.Cell], write.Profile));
        receipt = new(binding.BindingHash, states, _timing.CurTick, _timing.CurTime, omissions.Concat(observedOmissions));
        return null;
    }

    internal string? ValidateRunningMixtures(KsProcgenRequestSnapshot request, KsProcgenGasBindingResult binding,
        IReadOnlyList<KsProcgenAtmosCellState> states) =>
        Validate(request, binding, states, verifyMixtures: true, out _, scoped: true, stableOnly: true);

    private string? Validate(KsProcgenRequestSnapshot request, KsProcgenGasBindingResult binding,
        IReadOnlyList<KsProcgenAtmosCellState> states, bool verifyMixtures,
        out List<KsProcgenGasOmission> omissions, bool scoped = false, bool stableOnly = false)
    {
        omissions = binding.Omissions.ToList();
        var actual = states.Where(state => state.OwnedMixture).ToDictionary(state => state.Cell);
        var expected = binding.Domains.SelectMany(domain => domain.Cells).ToHashSet();
        if (scoped ? !expected.IsSubsetOf(actual.Keys) : !expected.SetEquals(actual.Keys))
            return "OwnedGasVolumeTopologyDrift";
        if (verifyMixtures && request.Utilities?.GasRestrictions is { } restrictions)
        foreach (var state in scoped ? expected.Select(cell => actual[cell]) : actual.Values)
        {
            if (restrictions.MinimumPressureKPa is { } minimumPressure && state.PressureKPa < minimumPressure ||
                restrictions.MaximumPressureKPa is { } maximumPressure && state.PressureKPa > maximumPressure ||
                restrictions.MinimumTemperatureKelvin is { } minimumTemperature && state.TemperatureKelvin < minimumTemperature ||
                restrictions.MaximumTemperatureKelvin is { } maximumTemperature && state.TemperatureKelvin > maximumTemperature ||
                restrictions.AllowedGases != null && state.Gases.Any(gas => gas.Moles > 0f && !restrictions.AllowedGases.Contains(gas.GasId)))
                return "OwnedGasRestrictionDrift";
        }
        foreach (var domain in binding.Domains)
        {
            foreach (var demand in domain.Demands.Where(demand => !stableOnly && demand.Profile.Requirement == KsProcgenAtmosphereRequirement.Preferred &&
                         demand.Profile.StateRequirement == KsProcgenAtmosphereState.StableAtRest))
                omissions.Add(new(demand.AssignmentId, domain.Id, "PreferredGasStabilityUnsupported") { RoomId = demand.RoomId });
            var cells = domain.Cells.ToHashSet();
            var visited = new HashSet<Vector2i>(); var pending = new Queue<Vector2i>();
            var leaking = false;
            if (domain.Cells.Count == 0) return "OwnedGasEmptyDomain";
            visited.Add(domain.Cells[0]); pending.Enqueue(domain.Cells[0]);
            while (pending.TryDequeue(out var cell))
            {
                foreach (var (offset, direction) in Cardinal)
                {
                    if ((actual[cell].OpenDirections & direction) == 0) continue;
                    var neighbor = cell + offset;
                    // Assigned gas must have an actual resting-state boundary. Never write a hard
                    // nominal state into space or an unassigned/foreign component and certify it.
                    if (!cells.Contains(neighbor))
                    {
                        if (domain.Demands.Any(demand => demand.Profile.Requirement == KsProcgenAtmosphereRequirement.Required &&
                                demand.Profile.Mode != KsProcgenAtmosphereMode.Preserve)) return "OwnedGasDomainLeaks";
                        leaking = true;
                        continue;
                    }
                    if ((actual[neighbor].OpenDirections & direction.GetOpposite()) == 0) return "OwnedGasAsymmetricEdge";
                    if (visited.Add(neighbor)) pending.Enqueue(neighbor);
                }
            }
            if (visited.Count != cells.Count) return "OwnedGasDomainSplit";
            if (leaking)
            foreach (var demand in domain.Demands.Where(demand => demand.Profile.Mode != KsProcgenAtmosphereMode.Preserve))
                omissions.Add(new(demand.AssignmentId, domain.Id, "PreferredGasDomainLeaks") { RoomId = demand.RoomId });
            if (!verifyMixtures) continue;
            foreach (var demand in domain.Demands)
            {
                var profile = demand.Profile;
                if (profile.Mode == KsProcgenAtmosphereMode.Preserve ||
                    stableOnly && profile.StateRequirement != KsProcgenAtmosphereState.StableAtRest) continue;
                if (domain.Cells.All(cell => MatchesProfile(actual[cell], profile))) continue;
                if (stableOnly) return "HostedGasStableMixtureDrift";
                if (profile.Requirement == KsProcgenAtmosphereRequirement.Required) return "OwnedGasInitialStateDrift";
                omissions.Add(new(demand.AssignmentId, domain.Id, "PreferredGasInitialStateUnmet") { RoomId = demand.RoomId });
            }
        }
        return null;
    }

    private static bool MatchesProfile(KsProcgenAtmosCellState state, KsProcgenAtmosphereProfile profile)
    {
        var error = MeasureDeviation(state, profile, state.Gases.Sum(gas => (double) gas.Moles));
        return error.PressureKPa <= profile.PressureToleranceKPa &&
            (profile.Mode == KsProcgenAtmosphereMode.Vacuum ||
                error.TemperatureKelvin <= profile.TemperatureToleranceKelvin &&
                error.MoleFraction <= profile.FractionTolerance);
    }

    internal static (double PressureKPa, double? TemperatureKelvin, double? MoleFraction) MeasureDeviation(
        KsProcgenAtmosCellState state, KsProcgenAtmosphereProfile profile, double totalMoles)
    {
        var pressure = Math.Abs((double) state.PressureKPa - profile.PressureKPa!.Value);
        if (profile.Mode == KsProcgenAtmosphereMode.Vacuum)
            return (pressure, null, null);
        var temperature = Math.Abs((double) state.TemperatureKelvin - profile.TemperatureKelvin!.Value);
        if (!double.IsFinite(totalMoles) || totalMoles <= 0)
            return (pressure, temperature, null);

        var requested = profile.MoleFractions.ToDictionary(gas => gas.GasId, gas => (double) gas.Fraction, StringComparer.Ordinal);
        var maximumFractionError = 0d;
        foreach (var gas in state.Gases)
        {
            requested.Remove(gas.GasId, out var desiredFraction);
            maximumFractionError = Math.Max(maximumFractionError, Math.Abs(gas.Moles / totalMoles - desiredFraction));
        }
        foreach (var missingFraction in requested.Values)
            maximumFractionError = Math.Max(maximumFractionError, missingFraction);
        return (pressure, temperature, maximumFractionError);
    }
}
