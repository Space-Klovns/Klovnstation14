using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenLayoutInstantiationSystem
{
    /// <summary>Finish selection and native source preparation before any map/grid/member allocation.</summary>
    private bool TryPrepareObservedCore(KsProcgenProject project, string areaId, KsProcgenRoomMapManifest source,
        KsProcgenRoomEntityExtraction extraction, int maximumMembers, out PreparedLayout? plan, out KsProcgenIssue? issue,
        KsProcgenLayoutInstantiationBudgets? budgets = null, CancellationToken cancellationToken = default,
        KsProcgenPackingSearchSession? packingSession = null, KsProcgenSourceWorkLedger? sourceWork = null, bool reusePendingSelection = false)
    {
        plan = null; issue = null; budgets ??= new();
        if (project == null || source == null || extraction == null || budgets.Packing == null ||
            budgets.Packing.GeometryWorkVersion != KsProcgenPackingBudgets.CurrentGeometryWorkVersion ||
            budgets.Packing.MaxGeometryWork is < 0 or > 64_000_000 ||
            budgets.MaximumCleanupSteps is < 0 or > 1_048_576 ||
            budgets.MaximumRoomInstances is < 0 or > 512 || budgets.MaximumTerrainCells is < 0 or > 65_536 ||
            budgets.MaximumSourceTileProbes is < 0 or > 1_048_576 || budgets.MaximumImageCharacters is < 0 or > 67_108_864 ||
            budgets.MaximumReferenceReadbackWork is < 0 or > 4_194_304 ||
            budgets.MaximumEligibilityOrientationProbes is < 0 or > KsProcgenPackingEligibility.MaximumOrientations ||
            budgets.MaximumEligibilityMemberProbes is < 0 or > 65_536 ||
            maximumMembers is < 0 or > KsProcgenPreviewOperationSystem.MaximumAllocationsPerStage)
            return Reject("InvalidLayoutInstantiationInput", "Source layout planning requires bounded captured inputs and shared allowances.", out issue);
        if (source.ProjectDeclarationHash != project.DeclarationHash || source.DocumentId != project.DocumentId ||
            source.Revision != project.Revision || extraction.SourceContentHash != source.ContentHash)
            return Reject("LayoutInstantiationSourceMismatch", "Project, room source and entity extraction must belong to the same captured revision.", out issue);
        if (!project.TryArea(areaId, out var area) || !area!.RequiresRoomMaps)
            return Reject("LayoutInstantiationSourcesRequired", "The requested area must use a room library or pinned map assets.", out issue);
        var request = area.Request.CopyRequest();
        if (request.Shape.PreservedCells.Count != 0)
            return Reject("LayoutInstantiationContextUnsupported", "Owned source layouts require authored bindings for preserved cells.", out issue);
        var families = area.Library?.Families ?? [];
        // Freeze caller configuration before any serializer or startup callback can mutate it.
        var maximumRooms = budgets.MaximumRoomInstances; var maximumTiles = budgets.MaximumTerrainCells;
        var maximumProbes = budgets.MaximumSourceTileProbes; var maximumImages = budgets.MaximumImageCharacters;
        var maximumReferenceWork = budgets.MaximumReferenceReadbackWork;
        var maximumEligibilityOrientations = budgets.MaximumEligibilityOrientationProbes;
        var maximumEligibilityMembers = budgets.MaximumEligibilityMemberProbes;
        if (sourceWork != null)
        {
            maximumRooms = Math.Min(maximumRooms, sourceWork.Remaining(KsProcgenSourceWorkKind.RoomInstances));
            maximumTiles = Math.Min(maximumTiles, sourceWork.Remaining(KsProcgenSourceWorkKind.TerrainTiles));
            maximumProbes = Math.Min(maximumProbes, sourceWork.Remaining(KsProcgenSourceWorkKind.SourceTileProbes));
            maximumImages = Math.Min(maximumImages, sourceWork.Remaining(KsProcgenSourceWorkKind.ImageCharacters));
            maximumReferenceWork = Math.Min(maximumReferenceWork, sourceWork.Remaining(KsProcgenSourceWorkKind.ReferenceReadback));
            maximumEligibilityOrientations = Math.Min(maximumEligibilityOrientations, sourceWork.Remaining(KsProcgenSourceWorkKind.EligibilityOrientations));
            maximumEligibilityMembers = Math.Min(maximumEligibilityMembers, sourceWork.Remaining(KsProcgenSourceWorkKind.EligibilityMembers));
        }
        var packingBudgets = new KsProcgenPackingBudgets
        {
            GeometryWorkVersion = budgets.Packing.GeometryWorkVersion,
            MaxGeometryWork = Math.Min(budgets.Packing.MaxGeometryWork,
                sourceWork?.Remaining(KsProcgenSourceWorkKind.PackingGeometryWork) ?? budgets.Packing.MaxGeometryWork),
            MaxSearchNodes = budgets.Packing.MaxSearchNodes, MaxCandidateProbes = budgets.Packing.MaxCandidateProbes,
            MaxSearchDepth = budgets.Packing.MaxSearchDepth, MaxRouteExpandedCells = budgets.Packing.MaxRouteExpandedCells,
            MaxRoomTransitWork = budgets.Packing.MaxRoomTransitWork, MaxRejectionWork = budgets.Packing.MaxRejectionWork,
            PreferredPrefabCoveragePercent = budgets.Packing.PreferredPrefabCoveragePercent,
        };
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryEligibility(families, project.RoomBindings, extraction, maximumEligibilityOrientations, maximumEligibilityMembers,
                    out var eligibility, out issue, cancellationToken, sourceWork: sourceWork)) return false;
            if (packingSession != null && !packingSession.Matches(request, families, eligibility!.Packing, allowDraftRoomTransit: true))
                return Reject("LayoutPackingSessionMismatch", "A retry session must match this frozen area, library and native eligibility.", out issue);
            if (reusePendingSelection && packingSession?.PendingSelection == null)
                return Reject("LayoutPackingPendingSelectionRequired", "Residual retries require this session's unchanged pending cover.", out issue);
            if (sourceWork != null)
            {
                if (packingSession != null && !sourceWork.ChargePackingGeometry(packingSession))
                    return Reject("PackingGeometryWorkBudget", "Existing packing work exceeds this source allowance.", out issue);
                packingBudgets.MaxGeometryWork = Math.Min(packingBudgets.MaxGeometryWork,
                    sourceWork.Remaining(KsProcgenSourceWorkKind.PackingGeometryWork));
            }
            KsProcgenPackingResult? packing = null;
            var chargedGeometry = true;
            try
            {
                packing = (reusePendingSelection ? packingSession!.PendingSelection! : packingSession?.Next(cancellationToken: cancellationToken,
                    maximumGeometryWork: packingBudgets.MaxGeometryWork)) ?? KsProcgenPackingPlanner.Plan(request, families,
                    budgets: packingBudgets, eligibility: eligibility!.Packing, allowDraftRoomTransit: true, cancellationToken: cancellationToken);
            }
            finally
            {
                if (packingSession != null)
                    chargedGeometry = sourceWork?.ChargePackingGeometry(packingSession) ?? true;
                else if (!reusePendingSelection)
                    chargedGeometry = sourceWork?.ChargeExecuted(KsProcgenSourceWorkKind.PackingGeometryWork,
                        packing?.GeometryWork ?? packingBudgets.MaxGeometryWork) ?? true;
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (!chargedGeometry) return Reject("PackingGeometryWorkBudget", "Shared source geometry work was exhausted.", out issue);
            if (packing == null) return Reject("InvalidPackingResult", "Packing did not return a complete result.", out issue);
            if (packing.Status != KsProcgenPackingStatus.GeometryReady)
            { issue = packing.Issue ?? new("LayoutInstantiationNoPacking", "No complete geometric layout was selected."); return false; }
            if (!KsProcgenLayoutConnectivity.TryCapture(request, packing, out var connectivity, out issue)) return false;
            var claims = packing.CellClaims.ToDictionary(entry => entry.Cell, entry => entry.Claim);
            var owners = packing.CellClaims.Where(entry => entry.Claim.Disposition == KsProcgenCellDisposition.Prefab)
                .GroupBy(entry => entry.Claim.OwnerId).ToDictionary(group => group.Key,
                    group => group.Select(entry => entry.Cell).ToHashSet(), StringComparer.Ordinal);
            var usedOwners = new HashSet<string>(StringComparer.Ordinal);
            var prepared = new List<PreparedRoom>(); var tileCount = 0; var probes = 0; var entities = 0;
            long images = 0; long minimumReferenceWork = 0;
            var preparationWork = new KsProcgenReferenceReadbackWork(maximum: maximumReferenceWork,
                cancellationToken: cancellationToken, sourceWork: sourceWork);
            var extractedRooms = extraction.Rooms.ToDictionary(room => room.Room.RoomAssetId, StringComparer.Ordinal);

            bool PrepareRoom(string assetId, Vector2i origin, int turns, IReadOnlySet<Vector2i> expectedCells,
                string? familyId, string? optionId, string memberId, string ownerId,
                IReadOnlyList<KsProcgenPortGeometry> ports, string? constantRegionId, out KsProcgenIssue? issue)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (prepared.Count >= maximumRooms || sourceWork?.Spend(KsProcgenSourceWorkKind.RoomInstances) == false) return Reject("LayoutInstantiationRoomBudget", "Selected room instances exceed their shared allowance.", out issue);
                if (!_terrain.TryPrepare(source, extraction, assetId, origin, turns, out var terrain, out issue,
                        maximumTiles: maximumTiles - tileCount, maximumSourceTileProbes: maximumProbes - probes,
                        cancellationToken: cancellationToken, sourceWork: sourceWork)) return false;
                if (terrain!.Tiles.Count != expectedCells.Count || terrain.Tiles.Any(tile => !expectedCells.Contains(tile.Cell)))
                    return Reject("LayoutInstantiationBindingMismatch", "A copied source footprint does not exactly match its reservation.", out issue);
                var room = extractedRooms[assetId];
                entities += room.Entities.Count;
                if (entities > maximumMembers)
                    return Reject("LayoutInstantiationAllocationBudget", "All selected source members exceed the remaining allocation allowance.", out issue);
                if (!_rooms.TryPrepare(extraction, assetId, origin, turns, room.Entities.Count,
                        out var entityPlan, out issue, maximumImageCharacters: maximumImages - (int) images,
                        cancellationToken: cancellationToken, sourceWork: sourceWork, preparationWork: preparationWork))
                {
                    if (issue?.Code == "RoomInstantiationImageBudget")
                        return Reject("LayoutInstantiationImageBudget", "All selected copies exceed their shared image allowance.", out issue);
                    return false;
                }
                foreach (var member in entityPlan!.Members)
                {
                    // Membership is checked before startup, after the room starts, and after
                    // every room starts. Reference slots are inspected in the latter two passes.
                    minimumReferenceWork++; // Complete pre-startup member/lifecycle/pose observation.
                    minimumReferenceWork += 3L * (member.Source.RequiredComponentTypes.Count +
                        member.Source.RemovedComponentTypes.Count);
                    // Every successful network audit must enumerate at least the enabled
                    // registered declarations; callback-added entries consume further work.
                    foreach (var flag in member.Source.ComponentNetwork)
                        if (flag.NetSyncEnabled && Factory.TryGetRegistration(flag.ComponentType, out var registration) && registration.Networked)
                            minimumReferenceWork += 3L;
                    foreach (var location in member.Source.ReferenceLocations)
                        minimumReferenceWork += 3L * (location.Path.Length + 1);
                    foreach (var shape in member.Source.ReferenceShapes)
                        minimumReferenceWork += 3L * (shape.MetadataCharacters + 1);
                    foreach (var set in member.Source.ReferenceSets)
                        minimumReferenceWork += 3L * (set.Path.Length + 1);
                    if (minimumReferenceWork > maximumReferenceWork - preparationWork.Used)
                        return Reject("LayoutInstantiationReferenceBudget", "Authored reference paths already exceed the shared audit allowance.", out issue);
                }
                images += entityPlan.ImageCharacters;
                tileCount += terrain.Tiles.Count; probes += terrain.SourceTileProbes;
                prepared.Add(new(familyId, optionId, memberId, assetId, ownerId, origin, turns, terrain, entityPlan, ports, constantRegionId));
                return true;
            }

            var pinned = extraction.Constants.Where(binding => binding.AreaId == areaId)
                .ToDictionary(binding => binding.RegionId, StringComparer.Ordinal);
            if (pinned.Count != connectivity!.ConstantRegions.Count)
                return Reject("LayoutInstantiationConstantBindingMismatch", "Every pinned region needs an exact captured source binding.", out issue);
            foreach (var region in connectivity.ConstantRegions)
            {
                if (!pinned.TryGetValue(region.Id, out var binding) || binding.RoomAssetId != region.SourceId ||
                    binding.Origin != region.Origin || binding.QuarterTurns != region.QuarterTurns)
                    return Reject("LayoutInstantiationConstantBindingMismatch", "A pinned source binding differs from its authored transform or asset.", out issue);
                if (!PrepareRoom(binding.RoomAssetId, region.Origin, region.QuarterTurns, region.Cells.ToHashSet(),
                        null, null, region.Id, $"constant:{region.Id}", region.Ports, region.Id, out issue)) return false;
            }

            foreach (var placement in packing.Placements)
            {
                var placementClaims = placement.Claims.ToDictionary(entry => entry.Cell, entry => entry.Claim);
                var bindings = project.RoomBindings.Where(binding => binding.FamilyId == placement.FamilyId && binding.OptionId == placement.OptionId)
                    .OrderBy(binding => binding.MemberId, StringComparer.Ordinal).ToArray();
                if (bindings.Length == 0 && placement.Claims.Any(entry => entry.Claim.Disposition == KsProcgenCellDisposition.Prefab))
                    return Reject("LayoutInstantiationMissingBindings", "Every selected alternative needs complete source bindings.", out issue);
                foreach (var binding in bindings)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var origin = KsProcgenGeometry.TransformCell(binding.Origin, default, placement.Origin, placement.QuarterTurns);
                    var turns = (binding.QuarterTurns + placement.QuarterTurns) % 4;
                    if (!extractedRooms.TryGetValue(binding.RoomAssetId, out var extractedRoom) || extractedRoom.Room.Cells.Count == 0)
                        return Reject("LayoutInstantiationMissingBindings", "The selected member needs a captured, occupied room mask.", out issue);
                    var mask = extractedRoom.Room;
                    var anchorCell = KsProcgenGeometry.TransformCell(mask.Cells.First(), mask.SourceOrigin, origin, turns);
                    if (!claims.TryGetValue(anchorCell, out var claim) || claim.Disposition != KsProcgenCellDisposition.Prefab ||
                        !owners.TryGetValue(claim.OwnerId, out var ownerCells) || !usedOwners.Add(claim.OwnerId) ||
                        ownerCells.Any(cell => !placementClaims.TryGetValue(cell, out var placedClaim) || placedClaim != claim))
                        return Reject("LayoutInstantiationBindingMismatch", "A copied source footprint does not exactly match its selected member reservation.", out issue);
                    var ports = Array.AsReadOnly(placement.Ports.Where(port => port.RoomId == claim.OwnerId)
                        .OrderBy(port => port.Id, StringComparer.Ordinal).ToArray());
                    if (!PrepareRoom(binding.RoomAssetId, origin, turns, ownerCells,
                            placement.FamilyId, placement.OptionId, binding.MemberId, claim.OwnerId, ports, null, out issue)) return false;
                }
            }
            if (usedOwners.Count != owners.Count) return Reject("LayoutInstantiationMissingBindings", "Some selected room claims have no complete source binding.", out issue);
            if (minimumReferenceWork > maximumReferenceWork - preparationWork.Used)
                return Reject("LayoutInstantiationReferenceBudget", "Graph preparation leaves insufficient work for the known native audits.", out issue);
            if (!_definitions.Matches(extraction.Definitions, out issue)) return false;
            cancellationToken.ThrowIfCancellationRequested();
            plan = new(this, project.DocumentId, project.Revision, project.DeclarationHash, areaId, source.ContentHash,
                extraction, packing, prepared.ToArray(), entities, tileCount, probes, (int) images, eligibility!, maximumReferenceWork - preparationWork.Used, connectivity!, sourceWork);
            return true;
        }
        catch (OperationCanceledException)
        { return Reject("LayoutInstantiationCancelled", "Source layout preparation was cancelled before writing.", out issue); }
        catch (Exception exception)
        {
            Log.Debug($"Selected layout preparation failed: {exception}");
            return Reject("LayoutInstantiationEngineFailure", "Selected layout source preparation failed before writing.", out issue);
        }
    }
}
