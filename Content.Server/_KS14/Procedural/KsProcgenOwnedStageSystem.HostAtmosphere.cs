using System.Globalization;
using System.Linq;
using System.Threading;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Procedural;
using Content.Shared.Atmos;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

// Detached values from the native grid's persisted mixtures. Transient reactions and
// simulation queues are outside native grid replay.
internal sealed record KsProcgenHostedStoredMixture(float Volume, float Temperature, bool Immutable, float[] Moles)
{
    internal bool Matches(KsProcgenHostedStoredMixture other) =>
        Volume == other.Volume && Temperature == other.Temperature && Immutable == other.Immutable &&
        Moles.AsSpan().SequenceEqual(other.Moles);
}

internal sealed record KsProcgenHostedAtmosphereObservation(int DraftDomains, int OpenBoundaryDomains,
    int SharedHostDomains, int AssignedDomains, int Omissions, string? IssueCode)
{
    internal int VerifiedMixtureCells { get; init; }
}

public sealed partial class KsProcgenOwnedStageSystem
{
    [Dependency] private AtmosphereSystem _hostAtmosphere = default!;
    private static readonly (Vector2i Offset, AtmosDirection Direction)[] HostGasSteps =
        [(new(0, 1), AtmosDirection.North), (new(1, 0), AtmosDirection.East),
         (new(0, -1), AtmosDirection.South), (new(-1, 0), AtmosDirection.West)];

    private KsProcgenHostedAtmosphereObservation AuditHostedAtmosphere(EntityUid grid, KsProcgenRequest request,
        KsProcgenHostedDraft draft, Func<string?> initializeMap, Func<bool> ownsInitializedFrame,
        out string? startupFailure, CancellationToken cancellationToken, EntityUid? runningMap,
        KsProcgenSourceWorkLedger? nativeWork, out KsProcgenAtmosphereObservationPlan? gasPlan)
    {
        startupFailure = null;
        gasPlan = null;
        var terrain = draft.Host.Terrain.Keys.Concat(draft.Scene.Tiles.Select(tile => tile.Cell)).Distinct().ToArray();
        var sampleIssue = _hostAtmosphere.KsObserveProcgenGasTopology(grid, terrain, out var volumes, cancellationToken);
        if (sampleIssue != null)
            return new(0, 0, 0, 0, 0, sampleIssue);
        if (!KsProcgenGeometry.TryNormalize(request, out var shape, out var issue))
            return new(0, 0, 0, 0, 0, issue!.Code);

        var domains = new List<KsProcgenGasDomainTarget>();
        var openDomains = new HashSet<string>(StringComparer.Ordinal);
        var draftDomains = 0;
        var sharedDomains = 0;
        var exposedDomains = 0;
        var remaining = volumes.Keys.ToHashSet();
        var draftFloor = draft.Scene.Floor;
        foreach (var root in volumes.Keys.OrderBy(cell => cell.Y).ThenBy(cell => cell.X))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!remaining.Remove(root))
                continue;
            var id = $"Gas/{root.X.ToString(CultureInfo.InvariantCulture)}/{root.Y.ToString(CultureInfo.InvariantCulture)}";
            var cells = new List<Vector2i>();
            var pending = new Queue<Vector2i>();
            pending.Enqueue(root);
            var exposed = false;
            var meetsDraft = false;
            var meetsHost = false;
            while (pending.TryDequeue(out var cell))
            {
                cancellationToken.ThrowIfCancellationRequested();
                cells.Add(cell);
                meetsDraft |= draftFloor.Contains(cell);
                meetsHost |= draft.Host.Terrain.ContainsKey(cell) && !shape!.CanWrite(cell);
                foreach (var (step, direction) in HostGasSteps)
                {
                    if ((volumes[cell] & direction) == 0)
                        continue;
                    var neighbor = cell + step;
                    if (!volumes.ContainsKey(neighbor))
                        exposed = true;
                    else if (remaining.Remove(neighbor))
                        pending.Enqueue(neighbor);
                }
            }
            if (!meetsDraft)
                continue;
            if (domains.Count >= 4096)
                return new(draftDomains, exposedDomains, sharedDomains, 0, 0, "HostedGasDomainBudget");
            draftDomains++;
            if (exposed)
            {
                openDomains.Add(id);
                exposedDomains++;
            }
            if (meetsHost)
                sharedDomains++;
            domains.Add(new(id, cells));
        }

        if (!KsProcgenRequestSnapshot.TryCapture(ProtoMan, request, out var snapshot, out issue))
            return new(draftDomains, exposedDomains, sharedDomains, 0, 0, issue!.Code);
        var rooms = draft.Proposal.Themes!.Regions.Select(region =>
            new KsProcgenGasRoomTarget(region.Id, region.FloorCells, region.Theme.Content?.Atmosphere)).ToArray();
        var binding = KsProcgenGasBindings.Bind(snapshot!, rooms, domains, cancellationToken: cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (binding.Status != KsProcgenGasBindingStatus.Bound)
            return new(draftDomains, exposedDomains, sharedDomains, 0, 0, binding.Issue!.Code);

        var assigned = binding.Domains.Where(domain => domain.Demands.Any(demand =>
            demand.Profile.Mode != KsProcgenAtmosphereMode.Preserve)).ToArray();
        var requiredBoundaryMissing = assigned.Any(domain => openDomains.Contains(domain.Id) && domain.Demands.Any(demand =>
            demand.Profile.Mode != KsProcgenAtmosphereMode.Preserve &&
            demand.Profile.Requirement == KsProcgenAtmosphereRequirement.Required));
        var preferredOpenDomains = assigned.Count(domain => openDomains.Contains(domain.Id));
        var requiredTicks = assigned.SelectMany(domain => domain.Demands)
            .Where(demand => demand.Profile.Mode != KsProcgenAtmosphereMode.Preserve &&
                demand.Profile.StateRequirement == KsProcgenAtmosphereState.StableAtRest)
            .Select(demand => demand.Profile.ObservationTicks)
            .DefaultIfEmpty(0).Max();
        var needsStability = snapshot!.Utilities?.GasRestrictions.MinimumObservationTicks != null ||
            assigned.Any(domain => domain.Demands.Any(demand =>
                demand.Profile.Requirement == KsProcgenAtmosphereRequirement.Required &&
                demand.Profile.StateRequirement == KsProcgenAtmosphereState.StableAtRest));
        string? code = null;
        if (requiredBoundaryMissing)
            code = "HostedGasRequiredDomainOpen";
        else if (needsStability)
            code = "HostedGasStabilityUnverified";
        else if (preferredOpenDomains != 0)
            code = "HostedGasPreferredDomainOpen";
        var observation = new KsProcgenHostedAtmosphereObservation(draftDomains, exposedDomains, sharedDomains,
            assigned.Length, binding.Omissions.Count, code);
        if (requiredBoundaryMissing || needsStability && runningMap == null || assigned.Length == 0)
        {
            gasPlan = FailedPreparation(code);
            return observation;
        }

        startupFailure = initializeMap();
        if (startupFailure != null)
            return observation;
        var preparationIssue = _hostAtmosphere.KsPrepareProcgenGas(grid, terrain, out var states);
        cancellationToken.ThrowIfCancellationRequested();
        if (preparationIssue != null)
        {
            gasPlan = FailedPreparation(preparationIssue);
            return observation with { IssueCode = preparationIssue };
        }
        // Startup must preserve the transfer graph used to bind room and domain requirements.
        if (states.Count(state => state.OwnedMixture) != volumes.Count ||
            states.Any(state => state.OwnedMixture &&
                (!volumes.TryGetValue(state.Cell, out var directions) || state.OpenDirections != directions)))
        {
            gasPlan = FailedPreparation("HostedGasStartupTopologyDrift");
            return observation with { IssueCode = "HostedGasStartupTopologyDrift" };
        }

        var fillIssue = _ownedAtmosphere.InitializePreparedMixtures(grid, snapshot!, binding, terrain, states,
            ownsInitializedFrame, out var receipt, out var writtenCells, scoped: true, cancellationToken: cancellationToken);
        if (fillIssue != null)
        {
            gasPlan = FailedPreparation(fillIssue);
            return observation with { IssueCode = fillIssue };
        }
        if (requiredTicks > 0 && runningMap is { } map)
        {
            gasPlan = _ownedAtmosphere.PrepareObservation(grid, map, snapshot, binding, receipt!, terrain, requiredTicks, nativeWork);
            if (gasPlan.PreparationIssue is { } preparationCode)
            {
                return observation with { IssueCode = preparationCode };
            }
        }
        return observation with { VerifiedMixtureCells = writtenCells, Omissions = receipt!.Omissions.Count };

        KsProcgenAtmosphereObservationPlan? FailedPreparation(string? reason) =>
            requiredTicks > 0 && runningMap != null && reason != null
                ? new(requiredTicks, 0, () => null, () => reason, reason)
                : null;
    }
}
