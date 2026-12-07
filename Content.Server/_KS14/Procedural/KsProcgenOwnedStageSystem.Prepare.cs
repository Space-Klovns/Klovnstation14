using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenOwnedStageSystem
{
    /// <summary>Frozen procedural portion inside a caller-owned transaction; not a retained stage.</summary>
    internal sealed record PlacedScene(EntityUid FrameUid, KsProcgenRequestSnapshot Request,
        KsProcgenOwnedInteriorResult Proposal, KsProcgenOwnedScene Scene, KsProcgenPrototypeManifest Prototypes,
        IReadOnlyList<EntityUid> Entities, IReadOnlyList<IReadOnlyDictionary<string, EntityUid>> Assemblies);

    /// <summary>Finish captured write intents without allocating a map, grid or scene member.</summary>
    internal KsProcgenOwnedStageResult? PrepareScene(KsProcgenRequest request, string themeId,
        out PreparedScene? prepared, KsProcgenOwnedPlanBudgets? planningBudgets = null,
        KsProcgenOwnedStageBudgets? stageBudgets = null, KsProcgenThemeCatalog? content = null,
        CancellationToken cancellationToken = default, KsProcgenThemeCatalog? utilityContent = null,
        bool requireStandaloneRetention = true, bool deferGasBinding = false,
        bool deferElectricalRouting = false, bool placeElectricalInfrastructure = true,
        KsProcgenPrototypeManifest? capturedDefinitions = null, int candidateOrdinal = 0,
        KsProcgenSourceWorkLedger? nativeWork = null, KsProcgenGeneratedPlanningWork? generatedWork = null,
        bool willObserveAtmosphere = false)
    {
        prepared = null;
        if (PendingCleanupFailure() is { } pendingFailure) return pendingFailure;
        if (candidateOrdinal is < 0 or > 63) return Failure(KsProcgenOwnedStageStatus.InvalidInput, "InvalidOwnedCandidateOrdinal");
        if (_operations.Active) return Failure(KsProcgenOwnedStageStatus.InvalidInput, "OwnedStageOperationActive");
        if (cancellationToken.IsCancellationRequested) return Failure(KsProcgenOwnedStageStatus.Cancelled, "OwnedStageCancelled");
        var budgets = stageBudgets ?? new();
        if (budgets.MaximumTerrainCells is < 1 or > 65_536 || budgets.MaximumSpawnedEntities is < 1 or >
                KsProcgenPreviewOperationSystem.MaximumAllocationsPerStage || budgets.MaximumPlacementWork is < 0 or > 131_072 ||
            budgets.PrototypeCapture == null)
            return Failure(KsProcgenOwnedStageStatus.InvalidInput, "InvalidOwnedStageBudget");
        if (budgets.MaximumPrototypeImageCharacters is < 0 or > 67_108_864 || budgets.MaximumElectricalWork is < 0 or > 1_000_000)
            return Failure(KsProcgenOwnedStageStatus.InvalidInput, "InvalidOwnedStageBudget");
        if (requireStandaloneRetention && !_ownership.CanRetain(KsProcgenStageKind.Owned))
            return Failure(KsProcgenOwnedStageStatus.BudgetExceeded, "OwnedStageRetentionBudget");
        if (!KsProcgenRequestSnapshot.TryCapture(ProtoMan, request, out var original, out var issue))
            return Failure(KsProcgenOwnedStageStatus.InvalidInput, issue!.Code);
        var resolved = original!.CopyRequest();
        // Resolve the standalone contract on a detached request. Authored entrance contracts remain intact.
        resolved.EntranceDomain ??= new();
        if (!KsProcgenRequestSnapshot.TryCapture(resolved, out var snapshot, out issue) ||
            !KsProcgenGeometry.TryNormalize(resolved, out var shape, out issue))
            return Failure(KsProcgenOwnedStageStatus.InvalidInput, issue!.Code);
        // There is no authoritative host/constant capture in this entry yet. Never replace it with blank space.
        if (resolved.ConstantRegions.Count != 0 || resolved.Shape.PreservedCells.Count != 0 ||
            resolved.EntranceDomain.Entrances.Count != 0 || shape!.TargetCells.Any(cell => !shape.CanWrite(cell)))
            return Failure(KsProcgenOwnedStageStatus.UnsupportedContent, "OwnedStageContextCaptureRequired");
        var context = new KsProcgenGroupRouteContext(new HashSet<Vector2i>(), new HashSet<Vector2i>(),
            new HashSet<Vector2i>(), true, true) { ExteriorIsEmptySpace = true };
        if (content == null && !KsProcgenThemeCatalog.TryCapture(ProtoMan, themeId, out content, out issue))
            return Failure(KsProcgenOwnedStageStatus.InvalidInput, issue!.Code);
        if (content!.Theme.Id != themeId) return Failure(KsProcgenOwnedStageStatus.InvalidInput, "MismatchedThemeCatalog");
        if (!KsProcgenElectricalProfiles.TryResolveSelection(ProtoMan, resolved.ElectricalProfile, resolved.Electrical,
                content.Theme.Electrical, out var electricalProfile, out issue))
            return Failure(KsProcgenOwnedStageStatus.InvalidInput, issue!.Code);
        if (!_planning.TryResolveElectricalUtilityContent(electricalProfile, utilityContent, out utilityContent, out issue))
            return Failure(KsProcgenOwnedStageStatus.InvalidInput, issue!.Code);
        var catalogs = utilityContent == null ? new[] { content } : new[] { content, utilityContent };
        if (!_prototypeManifestSystem.TrySelectCandidates(capturedDefinitions, catalogs.SelectMany(item => item.CandidateEntityIds())
                .Concat(electricalProfile == null ? [] : KsProcgenPlanningSystem.ElectricalPrototypeIds(electricalProfile)),
                catalogs.SelectMany(item => item.CandidateTileIds()), out var prototypes, out issue, limits: budgets.PrototypeCapture,
                cancellationToken: cancellationToken))
        {
            if (cancellationToken.IsCancellationRequested)
                return Failure(KsProcgenOwnedStageStatus.Cancelled, "PrototypeManifestCaptureCancelled");
            return Failure(issue!.Code.EndsWith("Budget", StringComparison.Ordinal) ? KsProcgenOwnedStageStatus.BudgetExceeded :
                issue.Code.StartsWith("Unsupported", StringComparison.Ordinal) ? KsProcgenOwnedStageStatus.UnsupportedContent :
                KsProcgenOwnedStageStatus.InvalidInput, issue.Code, message: issue.Message);
        }
        var proposal = _planning.Propose(resolved, themeId, context, [], budgets: planningBudgets, content: content, utilityContent: utilityContent, deferGasBinding: deferGasBinding,
            deferElectricalRouting: deferElectricalRouting, placeElectricalInfrastructure: placeElectricalInfrastructure, capturedDefinitions: prototypes, cancellationToken: cancellationToken, candidateOrdinal: candidateOrdinal);
        if (proposal.Status != KsProcgenOwnedPlanStatus.Candidate)
            return Failure(proposal.Status == KsProcgenOwnedPlanStatus.Cancelled ? KsProcgenOwnedStageStatus.Cancelled :
                proposal.Status == KsProcgenOwnedPlanStatus.BudgetExceeded ? KsProcgenOwnedStageStatus.BudgetExceeded :
                proposal.Status == KsProcgenOwnedPlanStatus.InvalidInput ? KsProcgenOwnedStageStatus.InvalidInput :
                KsProcgenOwnedStageStatus.Rejected, proposal.Issue!.Code, proposal: proposal);
        if (!willObserveAtmosphere && (proposal.Gas?.Domains.Any(domain => domain.Demands.Any(demand =>
                demand.Profile.StateRequirement == KsProcgenAtmosphereState.StableAtRest &&
                demand.Profile.Requirement == KsProcgenAtmosphereRequirement.Required)) == true ||
            resolved.Utilities?.GasRestrictions.MinimumObservationTicks != null))
            return Failure(KsProcgenOwnedStageStatus.UnsupportedContent, "OwnedGasStabilityUnsupported", proposal: proposal);
        var compileIssue = Compile(shape!, proposal, electricalProfile, out var scene);
        if (compileIssue != null) return Failure(KsProcgenOwnedStageStatus.InvalidInput, compileIssue, proposal: proposal);
        if (scene!.Tiles.Count > budgets.MaximumTerrainCells)
            return Failure(KsProcgenOwnedStageStatus.BudgetExceeded, "OwnedStageTerrainBudget", proposal: proposal);
        if (scene.EntityCount + 2 > budgets.MaximumSpawnedEntities)
            return Failure(KsProcgenOwnedStageStatus.BudgetExceeded, "OwnedStageSpawnBudget", proposal: proposal);
        if (scene.PlacementWork > budgets.MaximumPlacementWork)
            return Failure(KsProcgenOwnedStageStatus.BudgetExceeded, "OwnedStagePlacementBudget", proposal: proposal);
        var imageBodies = prototypes!.Bodies.Where(body => body.Kind == KsProcgenPrototypeBodyKind.Entity)
            .ToDictionary(body => body.PrototypeId, StringComparer.Ordinal);
        long imageCharacters = 0;
        foreach (var id in scene.Entities.Select(entity => entity.PrototypeId).Concat(scene.Assemblies.SelectMany(assembly =>
                     assembly.Poses.Members.Select(member => member.Support.EntityPrototypeId))))
        {
            if (!imageBodies.TryGetValue(id, out var body))
                return Failure(KsProcgenOwnedStageStatus.Rejected, "UncapturedPrototypeReference", proposal: proposal);
            imageCharacters += 4L * ((long) body.CanonicalBody.Length + body.CanonicalMetadata.Length);
            if (imageCharacters > budgets.MaximumPrototypeImageCharacters)
                return Failure(KsProcgenOwnedStageStatus.BudgetExceeded, "OwnedStagePrototypeImageBudget", proposal: proposal);
        }
        if (!_prototypeManifestSystem.Matches(prototypes!, out issue, cancellationToken: cancellationToken))
            return Failure(cancellationToken.IsCancellationRequested ? KsProcgenOwnedStageStatus.Cancelled :
                KsProcgenOwnedStageStatus.Rejected, issue!.Code, proposal: proposal);
        prepared = new(this, snapshot!, proposal, scene, prototypes!, budgets, (int) imageCharacters, nativeWork, generatedWork);
        return null;
    }

    /// <summary>
    /// Opaque captured scene, bound to this system and usable by one materialization attempt.
    /// This standalone receipt does not authorize writing into preserved/source-owned cells.
    /// </summary>
    internal sealed class PreparedScene
    {
        private readonly KsProcgenOwnedStageSystem _owner;
        private readonly KsProcgenRequestSnapshot _request;
        private readonly KsProcgenOwnedInteriorResult _proposal;
        private readonly KsProcgenOwnedScene _scene;
        private readonly KsProcgenPrototypeManifest _prototypes;
        private readonly KsProcgenOwnedStageBudgets _budgets;
        private int _consumed;
        private readonly KsProcgenSourceWorkLedger? _nativeWork;
        private readonly KsProcgenGeneratedPlanningWork? _generatedWork;

        internal PreparedScene(KsProcgenOwnedStageSystem owner, KsProcgenRequestSnapshot request,
            KsProcgenOwnedInteriorResult proposal, KsProcgenOwnedScene scene,
            KsProcgenPrototypeManifest prototypes, KsProcgenOwnedStageBudgets budgets, int imageCharacters,
            KsProcgenSourceWorkLedger? nativeWork, KsProcgenGeneratedPlanningWork? generatedWork)
        {
            _owner = owner; _request = request; _proposal = proposal; _scene = scene;
            _prototypes = prototypes; _budgets = budgets; ImageCharacters = imageCharacters;
            _nativeWork = nativeWork; _generatedWork = generatedWork;
        }

        internal int PlacementWork => _scene.PlacementWork;
        internal int ImageCharacters { get; }
        internal int TerrainCells => _scene.Tiles.Count;
        internal int MemberCount => _scene.EntityCount;
        internal KsProcgenOwnedInteriorResult Planning => _proposal;
        internal IReadOnlyList<KsProcgenOwnedSceneTile> Tiles => _scene.Tiles;

        internal KsProcgenOwnedStageResult Materialize(KsProcgenOwnedStageSystem consumer, CancellationToken cancellationToken)
        {
            if (!ReferenceEquals(_owner, consumer))
                return Failure(KsProcgenOwnedStageStatus.InvalidInput, "PreparedOwnedSceneOwnerMismatch");
            if (_proposal.GasBindingDeferred || _proposal.ElectricalRoutingDeferred)
                return Failure(KsProcgenOwnedStageStatus.UnsupportedContent, "PreparedOwnedSceneRequiresParentUtilities");
            if (Interlocked.CompareExchange(ref _consumed, 1, 0) != 0)
                return Failure(KsProcgenOwnedStageStatus.InvalidInput, "PreparedOwnedSceneConsumed");
            if (!consumer._prototypeManifestSystem.Matches(_prototypes, out var issue))
                return Failure(KsProcgenOwnedStageStatus.Rejected, issue!.Code);
            return consumer.Allocate(_request, _proposal, _scene, _prototypes, _budgets, cancellationToken, _nativeWork, _generatedWork);
        }

        internal KsProcgenOwnedStageResult? Place(KsProcgenOwnedStageSystem consumer, EntityUid frameUid,
            List<EntityUid> allocations, int maximumAllocations, out PlacedScene? placed,
            CancellationToken cancellationToken = default)
        {
            placed = null;
            if (!ReferenceEquals(_owner, consumer))
                return Failure(KsProcgenOwnedStageStatus.InvalidInput, "PreparedOwnedSceneOwnerMismatch");
            if (cancellationToken.IsCancellationRequested)
                return Failure(KsProcgenOwnedStageStatus.Cancelled, "OwnedStageCancelled");
            if (allocations == null || maximumAllocations is < 1 or > KsProcgenPreviewOperationSystem.MaximumAllocationsPerStage)
                return Failure(KsProcgenOwnedStageStatus.InvalidInput, "PreparedOwnedScenePlacementContext");
            maximumAllocations = Math.Min(maximumAllocations, _budgets.MaximumSpawnedEntities);
            if (allocations.Count > maximumAllocations)
                return Failure(KsProcgenOwnedStageStatus.BudgetExceeded, "OwnedStageSpawnBudget");
            if (!consumer._roomTerrainSystem.CheckContext(frameUid, allocations, maximumAllocations, out _))
                return Failure(KsProcgenOwnedStageStatus.InvalidInput, "PreparedOwnedScenePlacementContext");
            if (Interlocked.CompareExchange(ref _consumed, 1, 0) != 0)
                return Failure(KsProcgenOwnedStageStatus.InvalidInput, "PreparedOwnedSceneConsumed");
            try
            {
                var grid = (frameUid, consumer.Comp<MapGridComponent>(frameUid));
                var failure = consumer.PlaceScene(_scene, _prototypes, _proposal, grid, allocations,
                    maximumAllocations, out var entities, out var assemblies, cancellationToken);
                if (failure != null) return failure;
                placed = new(frameUid, _request, _proposal, _scene, _prototypes, entities.AsReadOnly(),
                    Array.AsReadOnly(assemblies.Select(members => (IReadOnlyDictionary<string, EntityUid>)
                        new ReadOnlyDictionary<string, EntityUid>(new Dictionary<string, EntityUid>(members, StringComparer.Ordinal))).ToArray()));
                return null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            { return Failure(KsProcgenOwnedStageStatus.Cancelled, "OwnedStageCancelled"); }
            catch (KsProcgenCapturedPrototypeException exception)
            { return Failure(KsProcgenOwnedStageStatus.Rejected, exception.Code); }
            catch (Exception exception)
            {
                consumer.Log.Debug($"Prepared procedural scene placement failed: {exception}");
                return Failure(KsProcgenOwnedStageStatus.EngineFailure, "OwnedStageEngineFailure");
            }
        }
    }

    internal KsProcgenOwnedStageResult MaterializePrepared(PreparedScene prepared,
        CancellationToken cancellationToken = default)
    {
        if (prepared == null) return Failure(KsProcgenOwnedStageStatus.InvalidInput, "InvalidPreparedOwnedScene");
        if (_operations.Active) return Failure(KsProcgenOwnedStageStatus.InvalidInput, "OwnedStageOperationActive");
        if (cancellationToken.IsCancellationRequested) return Failure(KsProcgenOwnedStageStatus.Cancelled, "OwnedStageCancelled");
        if (!_ownership.CanRetain(KsProcgenStageKind.Owned))
            return Failure(KsProcgenOwnedStageStatus.BudgetExceeded, "OwnedStageRetentionBudget");
        return prepared.Materialize(this, cancellationToken);
    }
}
