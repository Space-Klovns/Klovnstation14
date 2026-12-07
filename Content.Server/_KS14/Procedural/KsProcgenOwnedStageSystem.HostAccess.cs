using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenHostedAccessObservation(int CleanDomainCells, int ProtectedCells,
    int Ports, int Networks, int ExpandedCells, string? IssueCode);

public sealed partial class KsProcgenOwnedStageSystem
{
    private bool TryAuditHostedAccess(EntityUid grid, KsProcgenRequest request, KsProcgenHostedDraft draft,
        IReadOnlyList<EntityUid> members,
        out KsProcgenHostedAccessObservation? observation, out KsProcgenIssue? issue, CancellationToken cancellationToken,
        KsProcgenSourceWorkLedger? nativeWork = null)
    {
        observation = null;
        if (!KsProcgenGeometry.TryNormalize(request, out var shape, out issue) ||
            !_hostSnapshots.TryCapture(grid, request, out var snapshot, out issue, cancellationToken))
            return false;
        if (!draft.Host.Electrical.PreservesCableLandings(snapshot!.Electrical))
        {
            issue = new("HostedExistingCableDrift", "Placement changed an existing host cable landing.");
            return false;
        }
        if (draft.Proposal.Electrical is { } plan && !snapshot.Electrical.MatchesDraftLandings(plan))
        {
            issue = new("HostedElectricalLandingMismatch", "A routed cable or converter did not have its expected native landing.");
            return false;
        }

        var topology = draft.Scene.AccessTopology!;
        var clean = snapshot!.Terrain.Keys.Where(cell => !snapshot.ObstructedCells.Contains(cell)).ToHashSet();
        var floor = clean.Where(shape!.ContainsTarget).ToHashSet();
        var host = clean.Where(cell => !shape.ContainsTarget(cell)).ToHashSet();
        var blockedThresholds = shape.Entrances.SelectMany(entrance => entrance.ThresholdCells)
            .Where(cell => snapshot.Terrain.ContainsKey(cell) && snapshot.ObstructedCells.Contains(cell) &&
                !snapshot.DoorCells.Contains(cell)).ToHashSet();
        var protectedCells = draft.Proposal.Partition!.ProtectedCells
            .Concat(draft.Proposal.Themes!.Regions.SelectMany(region => region.ProtectedPassageCells)).ToHashSet();
        var sealedPorts = draft.Proposal.Access!.Analysis!.SealedPorts.ToHashSet(StringComparer.Ordinal);
        var requiredSeals = shape.Entrances.Where(entrance => sealedPorts.Contains(entrance.PortId))
            .SelectMany(entrance => entrance.ThresholdCells);
        if (!TryComp<MapGridComponent>(grid, out var frame) || _hostLayouts.InspectHullCorners((grid, frame), [],
                members, null, cancellationToken, requiredCorners: requiredSeals) != null)
        {
            observation = new(floor.Count, protectedCells.Count, 0, 0, 0, "HostedSealedEntranceUnverified");
            return true;
        }

        // These are real fixture observations in one grid. They cannot certify the complete
        // host network or the ability of a particular actor to open a closed door.
        var scene = new KsProcgenEntranceScene(floor, host, blockedThresholds, HostContextComplete: false);
        var result = KsProcgenEntranceSceneAnalyzer.Analyze(request, topology.ConfigurationId, scene,
            maximumExpandedCells: Math.Min(131_072, nativeWork?.Remaining(KsProcgenSourceWorkKind.RouteExpandedCells) ?? 131_072),
            cancellationToken: cancellationToken);
        nativeWork?.ChargeExecuted(KsProcgenSourceWorkKind.RouteExpandedCells, result.ExpandedCells);
        cancellationToken.ThrowIfCancellationRequested();
        var code = result.Status == KsProcgenEntranceSceneStatus.Candidate
            ? null
            : result.Issue?.Code ?? "HostedAccessAnalysisFailed";
        if (code == null && !protectedCells.IsSubsetOf(clean))
            code = "HostedProtectedPassageObstructed";

        observation = new(floor.Count, protectedCells.Count, result.Ports.Count, result.Components.Count,
            result.ExpandedCells, code);
        return true;
    }
}
