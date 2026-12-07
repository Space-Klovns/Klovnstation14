using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Content.IntegrationTests;
using Content.Server._KS14.Procedural;
using Content.Server.Power.Components;
using Robust.Shared.GameObjects;
using Content.Shared._KS14.Procedural;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;

namespace Content.MapRenderer._KS14.Procedural;

/// <summary>Native diagnostic map export. Painting stays in the existing map renderer.</summary>
internal static class ProcgenShowcaseExporter
{
    internal static async Task<List<string>> Generate(IReadOnlyList<string> requested, string output, ITestContextLike testContext)
    {
        var names = requested.Count == 0 ? ProcgenShowcaseDefinitions.Names : requested.ToArray();
        if (names.Any(name => !ProcgenShowcaseDefinitions.Names.Contains(name, StringComparer.Ordinal)))
            throw new ArgumentException("Unknown procgen example. Use: " + string.Join(", ", ProcgenShowcaseDefinitions.Names));
        Directory.CreateDirectory(output);
        var files = new List<string>();
        await using var pair = await PoolManager.GetServerClient(settings: new PoolSettings { Fresh = true, Destructive = true }, testContext: testContext);
        await pair.Server.WaitPost(() =>
        {
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var planner = pair.Server.System<KsProcgenPlanningSystem>();
            var stages = pair.Server.System<KsProcgenOwnedStageSystem>();
            var loader = pair.Server.System<MapLoaderSystem>();
            var spec = ProcgenShowcaseDefinitions.Content();
            if (!KsProcgenContentDraft.TrySnapshot(spec, out var draft, out var issue) ||
                !KsProcgenThemeCatalog.TryCapture(prototypes, "DepartmentShowcase", out var catalog, out issue, assets: draft))
                throw new InvalidOperationException("Showcase content: " + issue);
            var budgets = new KsProcgenOwnedPlanBudgets
            {
                UseSizeGoals = true, MinimumRoomCells = 12, PreferredMaximumRoomCells = ProcgenShowcaseDefinitions.MaximumRoomFloorCells,
                MaximumReportedGraphExpansions = 1_000_000, MaximumFurnishingProbes = 65_536,
                MaximumSubdivisionProbes = 65_536, MaximumSubdivisionLayouts = 16,
            };
            var manifestSystem = pair.Server.System<KsProcgenPrototypeManifestSystem>();
            var captureLimits = new KsProcgenPrototypeManifestLimits
            {
                MaximumDefinitions = 4096, MaximumReferences = 131_072,
                MaximumNodes = 1_048_576, MaximumCharacters = 16_777_216,
                MaximumValidationNodes = 1_048_576,
            };
            if (!manifestSystem.TryCapture(catalog!, out var manifest, out issue, limits: captureLimits))
                throw new InvalidOperationException("Showcase native capture: " + issue);
            Console.WriteLine($"Showcase captured {manifest!.Bodies.Count} bodies and {manifest.Dependencies.Count} dependencies.");
            var stageBudgets = new KsProcgenOwnedStageBudgets { PrototypeCapture = captureLimits };
            var routeContext = new KsProcgenGroupRouteContext(new HashSet<Vector2i>(), new HashSet<Vector2i>(), new HashSet<Vector2i>(), true, true) { ExteriorIsEmptySpace = true };
            foreach (var name in names)
            {
                KsProcgenRequest? request = null;
                KsProcgenOwnedInteriorResult? plan = null;
                for (var attempt = 0; attempt < 12; attempt++)
                {
                    request = ProcgenShowcaseDefinitions.Request(name, 17 + attempt);
                    plan = planner.Propose(request, "DepartmentShowcase", routeContext, [], budgets: budgets, content: catalog, capturedDefinitions: manifest);
                    var rooms = plan.Themes?.Regions.Where(room => room.Kind == KsProcgenZoneKind.RoomProposal).ToArray() ?? [];
                    var irregular = plan.Partition?.Regions.SelectMany(region => region.Fill.Zones)
                        .Count(zone => zone.Kind == KsProcgenZoneKind.RoomProposal && Irregular(zone)) ?? 0;
                    var packs = rooms.Select(room => room.Theme.DominantEntityPackId).Distinct().ToArray();
                    var roomSizes = rooms.Select(room => room.FloorCells.Count).ToArray();
                    Console.WriteLine($"{name}: seed {request.Seed}, {plan.Status}, {rooms.Length} rooms, {irregular} irregular [{string.Join(",", packs)}], floor tiles [{string.Join(",", roomSizes)}], {plan.Issue}");
                    if (plan.Partition != null)
                        Console.WriteLine("Subdivision: " + string.Join("; ", plan.Partition.SizeGoalAttempts.Take(12)
                            .Select(attempt => $"{attempt.Strategy}/boundary{attempt.BoundaryVariant}/{attempt.Status}/{attempt.ReasonCode}")));
                    if (plan.Status == KsProcgenOwnedPlanStatus.Candidate && rooms.Length == 4 && irregular >= 2 &&
                        roomSizes.All(size => size is >= ProcgenShowcaseDefinitions.MinimumRoomFloorCells and <= ProcgenShowcaseDefinitions.MaximumRoomFloorCells) &&
                        new[] { "Kitchen", "Chemistry", "Engineering" }.All(packs.Contains)) break;
                    plan = null;
                }
                if (plan == null) throw new InvalidOperationException(name + ": no complete mixed-department plan found.");
                var result = stages.TryGenerate(request!, "DepartmentShowcase", planningBudgets: budgets, stageBudgets: stageBudgets, content: catalog, capturedDefinitions: manifest);
                if (result.Status != KsProcgenOwnedStageStatus.PositionedPreview || result.Stage == null)
                    throw new InvalidOperationException(name + ": native stage " + result.Status + ": " + result.Issue);
                var stage = result.Stage;
                try
                {
                    using var writer = new StringWriter(CultureInfo.InvariantCulture);
                    if (!loader.TrySaveGrid(stage.GridUid, writer, options: new SerializationOptions { ExpectPreInit = true }))
                        throw new IOException("Could not export " + name);
                    var path = Path.GetFullPath(Path.Combine(output, name + ".yml"));
                    File.WriteAllText(path, writer.ToString(), new UTF8Encoding(false));
                    var entities = pair.Server.ResolveDependency<IEntityManager>();
                    var receiverStates = new List<object>();
                    foreach (var uid in stage.Assemblies.SelectMany(room => room.Values))
                    {
                        if (!entities.TryGetComponent<ExtensionCableReceiverComponent>(uid, out var receiver)) continue;
                        var transform = entities.GetComponent<TransformComponent>(uid);
                        receiverStates.Add(new
                        {
                            Entity = entities.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID,
                            X = transform.LocalPosition.X, Y = transform.LocalPosition.Y,
                            transform.Anchored, receiver.Connectable, HasProvider = receiver.Provider != null,
                        });
                    }
                    var summary = new
                    {
                        Name = name, request!.Seed, State = "PositionedPreInitPreview", Published = false,
                        Notes = "Diagnostic map from the actual planner/stager. Native renderer initializes its private loaded copy; operating supply and publication are not certified.",
                        Rooms = plan.Themes!.Regions.Select(room => new { room.Id, Pack = room.Theme.DominantEntityPackId, Cells = room.FloorCells.Count }),
                        RawRoomShapes = plan.Partition!.Regions.SelectMany(region => region.Fill.Zones)
                            .Select(zone => new { zone.Id, Cells = zone.Cells.Count, NonRectangular = Irregular(zone) }),
                        SurfaceAnchorIntents = plan.Furnishings.Where(room => room.Proposal.Layered != null)
                            .SelectMany(room => room.Proposal.Layered!.Access.Poses!.Members
                                .Where(pose => pose.Support.Layer == KsProcgenPlacementLayer.Surface)
                                .Select(pose => new { room.RegionId, pose.Support.MemberId, Entity = pose.Support.EntityPrototypeId,
                                    pose.Support.SurfaceAnchored, X = pose.Position.X, Y = pose.Position.Y })),
                        MappedPowerReceivers = receiverStates,
                        plan.SemanticHash, plan.ExpandedCells, plan.FurnishingProbes,
                    };
                    File.WriteAllText(Path.Combine(output, name + ".json"), JsonSerializer.Serialize(summary,
                        options: new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
                    files.Add(path);
                    Console.WriteLine("Exported " + path);
                }
                finally
                {
                    if (!stages.Discard(stage)) throw new InvalidOperationException("Could not retire " + name);
                }
            }
        });
        return files;
    }

    private static bool Irregular(KsProcgenZone zone) => zone.Cells.Count > 0 &&
        (long) (zone.Cells.Max(cell => cell.X) - zone.Cells.Min(cell => cell.X) + 1) *
        (zone.Cells.Max(cell => cell.Y) - zone.Cells.Min(cell => cell.Y) + 1) != zone.Cells.Count;
}
