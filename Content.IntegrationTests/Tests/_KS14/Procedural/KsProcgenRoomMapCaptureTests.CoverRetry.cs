#nullable enable
using System.Linq;
using System.Numerics;
using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Procedural;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

public sealed partial class KsProcgenRoomMapCaptureTests
{
    [Test]
    public Task SourceCoverRetrySelectsAnotherWholeAlternativeAfterNativeGeometryRejection() => CheckCoverRetry(0);

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    [TestCase(6)]
    [TestCase(7)]
    [TestCase(8)]
    [TestCase(9)]
    public Task SourceCoverRetryAutomaticallyHandlesWholeAlternativesAndAbortConditions(int mode) => CheckCoverRetry(mode);

    private async Task CheckCoverRetry(int mode)
    {
        await AssertOnServer(() => WithSource(CopySource(allFloor: true).Replace("- proto: Paper", "- proto: ''")
            .Replace("- proto: Table", "- proto: KsProcgenRoomObstacleFixture"), (capture, project, bindings, root) =>
        {
            var spec = mode == 8 ? LayoutTransitProject(project, root.Bytes, 0) : PhysicalPortProject(project, root.Bytes, 0);
            var layouts = spec.Layouts!; var room = layouts.Rooms["Room"];
            layouts.Rooms["ClearRoom"] = new() { SourceKey = room.SourceKey, ContentFingerprint = room.ContentFingerprint,
                SourceOrigin = new(0, 1), Cells = room.Cells.ToList(), Ports = room.Ports.Select(port => new KsProcgenRoomPortSpec
                    { Id = port.Id, Threshold = port.Threshold, OutwardNormal = port.OutwardNormal }).ToList() };
            // Exterior fit makes the blocked option deterministically preferable before native rejection.
            room.ExteriorFacades = new() { new() { Cell = new(0, 0), OutwardNormal = new(0, 1) },
                new() { Cell = new(1, 0), OutwardNormal = new(0, 1) } };
            var option = layouts.Families["Choice"].Options.Single(); option.Id = "Blocked";
            layouts.Families["Choice"].Options.Add(new() { Id = "Clear", ReservationCells = option.ReservationCells.ToList(),
                GenerateCells = option.GenerateCells.ToList(), Members = new() { new() { Id = "Only", Room = "ClearRoom" } } });
            if (mode == 8) layouts.Families["Choice"].Options.Last().Members.Add(new()
                { Id = "Second", Room = "ClearRoom", Origin = new(2, 0) });
            project = Project(spec); var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            Assert.That(project.TryArea("Area", out var area), Is.True);
            Assert.That(KsProcgenPackingSearchSession.TryCreate(area!.Request.CopyRequest(), area.Library!.Families,
                out var session, out issue, allowDraftRoomTransit: true), Is.True, issue?.ToString());
            var stages = Pair.Server.System<KsProcgenSourceStageSystem>(); var maps = Pair.Server.System<SharedMapSystem>();
            var fixtures = Pair.Server.System<KsProcgenRoomFixtureSystem>(); var before = SEntMan.GetEntities().ToHashSet();
            var outsideUid = maps.CreateMap(out var outsideId);
            var actor = SEntMan.SpawnEntity("KsProcgenRoomActorFixture", new EntityCoordinates(outsideUid, new Vector2(20, 20)));
            var withoutAttempt = SEntMan.GetEntities().ToHashSet(); KsProcgenSourceStage? first = null; KsProcgenSourceStage? second = null;
            try
            {
                if (mode != 0)
                {
                    using var cancellation = new System.Threading.CancellationTokenSource();
                    if (mode == 3) cancellation.Cancel();
                    var callbacks = Pair.Server.System<KsProcgenRoomCopyTestSystem>();
                    var preparation = new KsProcgenLayoutInstantiationBudgets();
                    if (mode == 6) callbacks.StartupAction = _ => cancellation.Cancel();
                    if (mode == 7) callbacks.StartupAction = uid => SEntMan.EnsureComponent<Content.Shared.Doors.Components.DoorComponent>(uid);
                    if (mode == 9) callbacks.StartupAction = _ =>
                    {
                        preparation.Packing.MaxSearchNodes = 0; preparation.Packing.MaxCandidateProbes = 0;
                        preparation.Packing.MaxRejectionWork = 0;
                    };
                    KsProcgenSourceSearchResult result;
                    try
                    {
                        result = stages.SearchSourceGeometry(project, "Area", source, extraction!, actor, "Main",
                            maximumAttempts: mode == 2 ? 1 : 16,
                            maximumAllocations: mode == 5 ? 2 : 4096,
                            preparation: preparation,
                            connectivity: mode == 4 ? new() { MaximumExpandedCells = 0 } : null,
                            cancellationToken: cancellation.Token);
                    }
                    finally { callbacks.StartupAction = null; }
                    second = result.Stage;
                    Assert.That(result.Status, Is.EqualTo(mode switch
                    {
                        1 => KsProcgenSourceSearchStatus.GeometryObserved,
                        2 => KsProcgenSourceSearchStatus.AttemptLimit,
                        3 => KsProcgenSourceSearchStatus.Cancelled,
                        4 => KsProcgenSourceSearchStatus.ObservationFailed,
                        5 => KsProcgenSourceSearchStatus.PreparationFailed,
                        6 => KsProcgenSourceSearchStatus.Cancelled,
                        7 => KsProcgenSourceSearchStatus.Unsupported,
                        _ => KsProcgenSourceSearchStatus.GeometryObserved,
                    }), result.Issue?.ToString());
                    if (mode is 1 or 8 or 9)
                    {
                        Assert.That(result.Attempts, Is.EqualTo(2));
                        Assert.That(second!.Rooms.Count, Is.EqualTo(mode == 8 ? 2 : 1));
                        Assert.That(second.Rooms.All(selected => selected.OptionId == "Clear" && selected.AssetId == "ClearRoom"), Is.True);
                        Assert.That(result.Session!.RejectedCovers, Is.EqualTo(1));
                        Assert.That(result.Session.PendingSelection, Is.Null);
                        Assert.That(result.Work!.Used(KsProcgenSourceWorkKind.RoomInstances), Is.EqualTo(mode == 8 ? 4 : 2));
                        Assert.That(result.Work.Used(KsProcgenSourceWorkKind.Allocations), Is.GreaterThan(second.SpawnedEntityCount));
                        Assert.That(result.Connectivity!.Published || result.Connectivity.EngineAccessVerified ||
                            result.Connectivity.ResidualMaterialized, Is.False);
                        Assert.That(stages.Discard(second), Is.True); second = null;
                    }
                    else
                    {
                        Assert.That(result.Stage, Is.Null);
                        Assert.That(result.Attempts, Is.EqualTo(mode == 3 ? 0 : 1));
                        Assert.That(result.Session?.RejectedCovers ?? 0, Is.EqualTo(mode == 2 ? 1 : 0));
                    }
                    Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(withoutAttempt));
                    return;
                }
                Assert.That(stages.TryGenerate(project, "Area", source, extraction!, out first, out issue, packingSession: session), Is.True, issue?.ToString());
                Assert.That(first!.Rooms.Single().OptionId, Is.EqualTo("Blocked"));
                Assert.That(stages.TryInitialize(first).Status, Is.EqualTo(KsProcgenStageInitializationStatus.Initialized));
                var rejected = fixtures.InspectSourceLayoutConnectivity(first, actor, "Main");
                Assert.That(rejected.Observation.Status, Is.EqualTo(KsProcgenRoomFixtureStatus.Rejected), rejected.Observation.Reason);
                Assert.That(rejected.RoomPassages, Is.Empty); var firstNodes = session!.SearchNodes;
                Assert.That(stages.Discard(first), Is.True); Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(withoutAttempt));
                Assert.That(session.Reject(first.PackingDecision, out issue), Is.True, issue?.Code);
                Assert.That(stages.TryGenerate(project, "Area", source, extraction!, out second, out issue, packingSession: session), Is.True, issue?.ToString());
                Assert.That(second!.Rooms.Single().OptionId, Is.EqualTo("Clear"));
                Assert.That(session.SearchNodes, Is.GreaterThan(firstNodes)); Assert.That(session.RejectedCovers, Is.EqualTo(1));
                Assert.That(stages.TryInitialize(second).Status, Is.EqualTo(KsProcgenStageInitializationStatus.Initialized));
                var observed = fixtures.InspectSourceLayoutConnectivity(second, actor, "Main");
                Assert.That(observed.Observation.Status, Is.EqualTo(KsProcgenRoomFixtureStatus.Observed), observed.Observation.Reason);
                Assert.That(observed.Routing!.ReservedPassageCells, Is.EquivalentTo(second.GeneratedCells));
                Assert.That(observed.EngineAccessVerified || observed.ResidualMaterialized || observed.Published, Is.False);
                Assert.That(session.Accept(second.PackingDecision), Is.True); Assert.That(session.PendingSelection, Is.Null);
            }
            finally
            {
                if (first != null) stages.Discard(first); if (second != null) stages.Discard(second); maps.DeleteMap(outsideId);
                Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
            }
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        }));
    }
}
