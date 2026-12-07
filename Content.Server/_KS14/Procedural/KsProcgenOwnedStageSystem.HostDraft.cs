using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

/// <summary>Compiled intent plus observed overlap with the selected host, without a placement receipt.</summary>
internal sealed record KsProcgenHostedDraft(KsProcgenHostSnapshot Host, KsProcgenOwnedScene Scene, KsProcgenOwnedInteriorResult Proposal, int Rooms, int ExistingTiles,
    int ObstructedTiles, int OccupiedAnchorCells, int UnclassifiedBoundaryCells, ulong SemanticHash)
{
    internal string? CapturedThemeId { get; init; }
}

public sealed partial class KsProcgenOwnedStageSystem
{
    internal static string HostedThemeId(KsProcgenAreaBlob blob) => blob.Profile.Theme ?? "KsProcgenSimpleOffice";

    internal bool TryBuildHostedDraft(KsProcgenAreaBlob blob, int seed, KsProcgenHostSnapshot host,
        out KsProcgenHostedDraft? draft, out KsProcgenIssue? issue, CancellationToken cancellationToken = default,
        int candidateOrdinal = 0, KsProcgenGeneratedPlanningWork? work = null, KsProcgenThemeCatalog? frozenContent = null)
    {
        draft = null;
        if (!KsProcgenRequestSnapshot.TryCapture(ProtoMan, blob.CreateRequest(seed), out var captured, out issue))
            return false;
        if (captured!.DeclarationHash != host.RequestHash)
        {
            issue = new("HostDraftRequestMismatch", "The host snapshot belongs to a different captured request.");
            return false;
        }
        var request = captured.CopyRequest();
        if (!KsProcgenGeometry.TryNormalize(request, out var shape, out issue))
            return false;

        var themeId = HostedThemeId(blob);
        var content = frozenContent;
        if (content == null && !KsProcgenThemeCatalog.TryCapture(ProtoMan, themeId, out content, out issue))
            return false;
        if (!KsProcgenElectricalProfiles.TryResolveSelection(ProtoMan, request.ElectricalProfile, request.Electrical,
                content!.Theme.Electrical, out var electrical, out issue))
            return false;
        var context = host.RouteContext;
        var preserved = new Dictionary<(Vector2i, KsProcgenElectricalVoltage), string>();
        if (electrical?.Mode == KsProcgenElectricalMode.AutoDistribute)
        {
            if (host.Electrical.Terminals.Count != 0 || host.Electrical.AmbiguousCableCells != 0)
            {
                issue = new("HostedElectricalAmbiguousLandings", "Routing needs unambiguous cable cells and verified terminal edges.");
                return false;
            }
            var cables = host.Electrical.CaptureCandidates(shape!);
            context = context with { HostCableCandidates = cables, HostDoorReceivers = host.DoorReceivers };
            preserved = cables.ToDictionary(cable => (cable.Cell, cable.Voltage), cable => cable.PrototypeId);
        }
        // Same-grid witness data cannot establish exposure to vacuum, even when a neighbor tile is empty.
        var proposal = _planning.Propose(request, themeId, context, [], budgets: work?.RemainingPlanning ?? blob.CreateOwnedBudgets(),
            content: content, deferGasBinding: true, cancellationToken: cancellationToken, candidateOrdinal: candidateOrdinal);
        work?.ChargePlanning(proposal);
        if (proposal.Status != KsProcgenOwnedPlanStatus.Candidate)
        {
            issue = proposal.Issue ?? new("HostDraftUnavailable", "No complete hosted draft was selected.");
            return false;
        }
        if (proposal.Electrical != null && !host.Electrical.PreservesSeparateNetworks(proposal.Electrical.Cables, cancellationToken))
        {
            issue = new("HostedElectricalNetworkJoin", "The draft would connect previously separate host cable networks.");
            return false;
        }
        if (Compile(shape!, proposal, electrical, out var scene, preservedCables: preserved) is { } compileIssue)
        {
            issue = new(compileIssue, "The hosted draft did not compile to bounded native intents.");
            return false;
        }

        var budgets = work?.RemainingPlacement ?? new KsProcgenOwnedStageBudgets();
        if (scene!.Tiles.Count > budgets.MaximumTerrainCells ||
            scene.EntityCount + 2 > budgets.MaximumSpawnedEntities || scene.PlacementWork > budgets.MaximumPlacementWork)
        {
            issue = new("HostDraftPlacementBudget", "The native write intents exceed the staging allowance.");
            return false;
        }
        work?.ChargePlacement(scene.Tiles.Count, 0, scene.PlacementWork);
        var rooms = proposal.Themes!.Regions.Count(region => region.Kind == KsProcgenZoneKind.RoomProposal);
        var existing = scene.Tiles.Count(tile => host.Terrain.ContainsKey(tile.Cell));
        var obstructed = scene.Tiles.Count(tile => host.ObstructedCells.Contains(tile.Cell));
        var occupied = scene.Tiles.Count(tile => host.OccupiedAnchors.Contains(tile.Cell));
        draft = new(host, scene, proposal, rooms, existing, obstructed, occupied, proposal.Structure!.Boundary!.UnclassifiedStructuralCells.Count,
            proposal.SemanticHash) { CapturedThemeId = themeId };
        return true;
    }
}
