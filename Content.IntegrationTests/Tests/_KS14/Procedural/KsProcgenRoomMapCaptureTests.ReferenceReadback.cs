#nullable enable
using System;
using System.Linq;
using System.Threading;
using Content.Server._KS14.Procedural;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

[RegisterComponent]
public sealed partial class KsProcgenReadbackPropertyProbeComponent : Component
{
    public static int GetterCalls;
    private EntityUid _target;

    [DataField]
    public EntityUid Target
    {
        get { GetterCalls++; return _target; }
        set => _target = value;
    }
}

public sealed partial class KsProcgenRoomMapCaptureTests
{
    [Test]
    public async Task ReadbackRejectsComputedPropertiesWithoutExecutingTheirGetter()
    {
        var yaml = CopySource().Replace("      nested: {2: [10, 2]}\n",
            "      nested: {2: [10, 2]}\n    - type: KsProcgenReadbackPropertyProbe\n      target: 2\n");
        await AssertOnServer(() => WithSource(yaml, (capture, project, bindings, unusedRoot) =>
        {
            var spec = project.CopySpec(); spec.Layouts!.Rooms["Room"].Cells = new() { new(1, 0) }; project = Project(spec);
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            WithRoomCopyTransaction((frameUid, allocations) =>
            {
                var callbacks = Pair.Server.System<KsProcgenRoomCopyTestSystem>();
                var beforeAudit = KsProcgenReadbackPropertyProbeComponent.GetterCalls;
                var starts = 0; callbacks.StartupAction = _ => starts++;
                try
                {
                    Assert.That(Pair.Server.System<KsProcgenRoomInstantiationSystem>().TryInstantiate(extraction!, "Room", frameUid,
                        default, 0, allocations, 32, out var members, out issue), Is.False);
                    Assert.That(members, Is.Null); Assert.That(issue?.Code, Is.EqualTo("RoomInstantiationUninspectedComponent"));
                    Assert.That(starts, Is.Zero); Assert.That(allocations.Count, Is.EqualTo(2));
                    Assert.That(KsProcgenReadbackPropertyProbeComponent.GetterCalls, Is.EqualTo(beforeAudit));
                }
                finally { callbacks.StartupAction = null; }
            });
        }));
    }

    [Test]
    public async Task ReadbackIgnoresLargeRuntimeOnlyReferenceCollectionsAndHonorsCancellation()
    {
        await AssertOnServer(() => WithSource(CopySource(), (capture, project, bindings, unusedRoot) =>
        {
            var spec = project.CopySpec(); spec.Layouts!.Rooms["Room"].Cells = new() { new(1, 0) }; project = Project(spec);
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            WithRoomCopyTransaction((frameUid, allocations) =>
            {
                var copier = Pair.Server.System<KsProcgenRoomInstantiationSystem>();
                Assert.That(copier.TryInstantiate(extraction!, "Room", frameUid, default, 0, allocations, 32,
                    out var members, out issue), Is.True, issue?.ToString());
                var before = new KsProcgenReferenceReadbackWork();
                Assert.That(copier.VerifyGraph(extraction!, "Room", frameUid, default, 0, members!, out issue, referenceWork: before), Is.True, issue?.ToString());
                SEntMan.GetComponent<KsProcgenMapReferenceProbeComponent>(members![10]).RuntimeOnlyLinks =
                    Enumerable.Repeat(EntityUid.Invalid, 100_000).ToList();
                var after = new KsProcgenReferenceReadbackWork();
                Assert.That(copier.VerifyGraph(extraction!, "Room", frameUid, default, 0, members!, out issue, referenceWork: after), Is.True, issue?.ToString());
                Assert.That(after.Used, Is.EqualTo(before.Used));
                var cancelled = new KsProcgenReferenceReadbackWork(cancellationToken: new CancellationToken(canceled: true));
                Assert.Throws<OperationCanceledException>(() => copier.VerifyGraph(extraction!, "Room", frameUid, default, 0, members!,
                    out _, referenceWork: cancelled));
            });
        }));
    }

    [TestCase("unchanged")] [TestCase("entity")] [TestCase("network")] [TestCase("map")]
    [TestCase("sequence")] [TestCase("dictionary")]
    public async Task ExplicitNullableNullSlotsAreCapturedAndAuditedSeparatelyFromInvalidIds(string mode)
    {
        var yaml = CopySource().Replace("      target: 2\n", "      target: 2\n      nullableTarget: null\n" +
            "      nullableNetworkTarget: null\n      nullableMapTarget: null\n" +
            "      nullableTargets: [null, 2]\n      nullableLinks: {'empty': null, 'live': 2}\n");
        await AssertOnServer(() => WithSource(yaml, (capture, project, bindings, unusedRoot) =>
        {
            var spec = project.CopySpec(); spec.Layouts!.Rooms["Room"].Cells = new() { new(1, 0) }; project = Project(spec);
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var owner = extraction!.Rooms.Single().Entities.Single(entity => entity.YamlUid == 10);
            Assert.That(extraction.SchemaVersion, Is.EqualTo(6));
            Assert.That(owner.UninspectedComponentTypes, Is.Empty);
            Assert.That(owner.ReferenceLocations.Where(location => location.IsNull).Select(location => location.Path), Is.EquivalentTo(new[]
            { "/v:nullableTarget", "/v:nullableNetworkTarget", "/v:nullableMapTarget", "/v:nullableTargets/s:0", "/v:nullableLinks/v:empty" }));
            WithRoomCopyTransaction((frameUid, allocations) =>
            {
                var copier = Pair.Server.System<KsProcgenRoomInstantiationSystem>();
                Assert.That(copier.TryInstantiate(extraction, "Room", frameUid, default, 0, allocations, 32,
                    out var members, out issue), Is.True, issue?.ToString());
                var probe = SEntMan.GetComponent<KsProcgenMapReferenceProbeComponent>(members![10]);
                switch (mode)
                {
                    case "entity": probe.NullableTarget = EntityUid.Invalid; break;
                    case "network": probe.NullableNetworkTarget = NetEntity.Invalid; break;
                    case "map": probe.NullableMapTarget = MapId.Nullspace; break;
                    case "sequence": probe.NullableTargets[0] = EntityUid.Invalid; break;
                    case "dictionary": probe.NullableLinks["empty"] = EntityUid.Invalid; break;
                }
                Assert.That(copier.VerifyGraph(extraction, "Room", frameUid, default, 0, members, out issue),
                    Is.EqualTo(mode == "unchanged"), issue?.ToString());
                if (mode != "unchanged") Assert.That(issue?.Code, Is.EqualTo("RoomInstantiationReferenceDrift"));
                Assert.That(extraction.ComponentReferencesVerified || extraction.CopyReady, Is.False);
            });
        }));
    }

    private static void BreakReference(KsProcgenMapReferenceProbeComponent probe, string mode, EntityUid ownerUid)
    {
        switch (mode)
        {
            case "entity": probe.Target = EntityUid.Invalid; break;
            case "network": probe.NetworkTarget = NetEntity.Invalid; break;
            case "map": probe.MapTarget = MapId.Nullspace; break;
            case "nullable": probe.NullableTarget = null; break;
            case "nested-value": probe.Nested.Values.Single()[0] = NetEntity.Invalid; break;
            case "nested-key":
                var values = probe.Nested.Values.Single(); probe.Nested.Clear(); probe.Nested.Add(ownerUid, values);
                break;
            case "sequence": probe.Nested.Values.Single().Clear(); break;
            case "unrelated": probe.Count = 99999; probe.NumberText = "runtime cache"; break;
            default: throw new ArgumentOutOfRangeException(nameof(mode));
        }
    }

    [TestCase("entity")] [TestCase("network")] [TestCase("map")] [TestCase("nullable")]
    [TestCase("nested-value")] [TestCase("nested-key")] [TestCase("sequence")] [TestCase("removed-component")] [TestCase("unrelated")]
    public async Task CompleteStartupAuditsEveryAuthoredReferenceSlotAfterTheLastMember(string mode)
    {
        var yaml = CopySource().Replace("      target: 2\n", "      target: 2\n      nullableTarget: 2\n")
            .Replace("      name: Authored child\n", "      name: Authored child\n    - type: KsProcgenMapReferenceProbe\n");
        await AssertOnServer(() => WithSource(yaml, (capture, project, bindings, unusedRoot) =>
        {
            var spec = project.CopySpec(); spec.Layouts!.Rooms["Room"].Cells = new() { new(1, 0) }; project = Project(spec);
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            WithRoomCopyTransaction((frameUid, allocations) =>
            {
                var callbacks = Pair.Server.System<KsProcgenRoomCopyTestSystem>();
                var firstUid = EntityUid.Invalid; var calls = 0;
                callbacks.StartupAction = uid =>
                {
                    calls++;
                    if (firstUid == EntityUid.Invalid) { firstUid = uid; return; }
                    if (mode == "removed-component") SEntMan.RemoveComponent<KsProcgenMapReferenceProbeComponent>(firstUid);
                    else BreakReference(SEntMan.GetComponent<KsProcgenMapReferenceProbeComponent>(firstUid), mode, firstUid);
                };
                try
                {
                    var success = Pair.Server.System<KsProcgenRoomInstantiationSystem>().TryInstantiate(extraction!, "Room", frameUid,
                        default, 0, allocations, 32, out var members, out issue);
                    Assert.That(calls, Is.EqualTo(2));
                    Assert.That(success, Is.EqualTo(mode == "unrelated"), issue?.ToString());
                    if (mode != "unrelated")
                    { Assert.That(issue?.Code, Is.EqualTo(mode == "removed-component" ? "RoomInstantiationComponentMissing" : "RoomInstantiationReferenceDrift")); Assert.That(members, Is.Null); }
                }
                finally { callbacks.StartupAction = null; }
            });
        }));
    }

    [TestCase("entity")] [TestCase("network")] [TestCase("map")] [TestCase("nullable")]
    [TestCase("nested-value")] [TestCase("unrelated")]
    public async Task ExplicitPausedMapInitAuditDetectsReferenceChangesWithoutComparingUnrelatedRuntimeFields(string mode)
    {
        var yaml = CopySource(container: true).Replace("      target: 2\n", "      target: 2\n      nullableTarget: 2\n");
        await AssertOnServer(() => WithSource(yaml, (capture, project, bindings, unusedRoot) =>
        {
            var spec = project.CopySpec(); spec.Layouts!.Rooms["Room"].Cells = new() { new(1, 0) }; project = Project(spec);
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            WithRoomCopyTransaction((frameUid, allocations) =>
            {
                var copier = Pair.Server.System<KsProcgenRoomInstantiationSystem>();
                Assert.That(copier.TryInstantiate(extraction!, "Room", frameUid, default, 0, allocations, 32,
                    out var members, out issue), Is.True, issue?.ToString());
                var callbacks = Pair.Server.System<KsProcgenRoomCopyTestSystem>();
                callbacks.MapInitAction = uid => BreakReference(SEntMan.GetComponent<KsProcgenMapReferenceProbeComponent>(uid), mode, uid);
                try
                {
                    var maps = Pair.Server.System<SharedMapSystem>();
                    var mapId = SEntMan.GetComponent<TransformComponent>(frameUid).MapID;
                    maps.InitializeMap(mapId, unpause: false);
                    Assert.That(maps.IsPaused(mapId), Is.True);
                    Assert.That(maps.IsInitialized(mapId), Is.True);
                    Assert.That(copier.VerifyGraph(extraction!, "Room", frameUid, default, 0, members!, out issue,
                        afterMapInitialization: true), Is.EqualTo(mode == "unrelated"), issue?.ToString());
                    if (mode != "unrelated") Assert.That(issue?.Code, Is.EqualTo("RoomInstantiationReferenceDrift"));
                    Assert.That(copier.VerifyGraph(extraction!, "Room", frameUid, default, 0, members!, out issue), Is.False);
                    Assert.That(issue?.Code, Is.EqualTo("RoomInstantiationMemberDrift"), "The initialization phase must be explicit.");
                }
                finally { callbacks.MapInitAction = null; }
            });
        }));
    }

    [Test]
    public async Task NativeReferenceReadbackUsesTypedDictionaryKeysAndPreservesStringKeySpelling()
    {
        var yaml = CopySource().Replace("nested: {2: [10, 2]}", "nested: {02: [10, 2]}\n      numberedLinks: {02: 2}\n      namedLinks: {'02': 2, '2': 10}");
        await AssertOnServer(() => WithSource(yaml, (capture, project, bindings, unusedRoot) =>
        {
            var spec = project.CopySpec(); spec.Layouts!.Rooms["Room"].Cells = new() { new(1, 0) }; project = Project(spec);
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            WithRoomCopyTransaction((frameUid, allocations) =>
            {
                var copier = Pair.Server.System<KsProcgenRoomInstantiationSystem>();
                Assert.That(copier.TryInstantiate(extraction!, "Room", frameUid, default, 0, allocations, 32,
                    out var members, out issue), Is.True, issue?.ToString());
                var probe = SEntMan.GetComponent<KsProcgenMapReferenceProbeComponent>(members![10]);
                Assert.That(probe.NumberedLinks[2], Is.EqualTo(members[2]));
                Assert.That(probe.NamedLinks["02"], Is.EqualTo(members[2]));
                Assert.That(probe.NamedLinks["2"], Is.EqualTo(members[10]));
            });
        }));
    }

    [TestCase("entity")] [TestCase("network")] [TestCase("dictionary")]
    public async Task ReferenceReadbackRejectsLinksBorrowedFromAnotherCopyOnTheSameFrame(string kind)
    {
        await AssertOnServer(() => WithSource(CopySource(), (capture, project, bindings, unusedRoot) =>
        {
            var spec = project.CopySpec(); spec.Layouts!.Rooms["Room"].Cells = new() { new(1, 0) }; project = Project(spec);
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            WithRoomCopyTransaction((frameUid, allocations) =>
            {
                var copier = Pair.Server.System<KsProcgenRoomInstantiationSystem>();
                Assert.That(copier.TryInstantiate(extraction!, "Room", frameUid, default, 0, allocations, 32, out var first, out issue), Is.True, issue?.ToString());
                Assert.That(copier.TryInstantiate(extraction!, "Room", frameUid, new(5, 0), 0, allocations, 32, out var second, out issue), Is.True, issue?.ToString());
                var probe = SEntMan.GetComponent<KsProcgenMapReferenceProbeComponent>(first![10]);
                switch (kind)
                {
                    case "entity": probe.Target = second![2]; break;
                    case "network": probe.NetworkTarget = SEntMan.GetNetEntity(second![2]); break;
                    default:
                        var values = probe.Nested.Values.Single(); probe.Nested.Clear(); probe.Nested.Add(second![2], values);
                        break;
                }
                Assert.That(copier.VerifyGraph(extraction!, "Room", frameUid, default, 0, first, out issue), Is.False);
                Assert.That(issue?.Code, Is.EqualTo("RoomInstantiationReferenceDrift"));
            });
        }));
    }

    [Test]
    public async Task FinalLayoutAuditRejectsAnEarlierRoomsReferenceChangedByTheLastRoomsStartup()
    {
        await AssertOnServer(() => WithSource(CopySource().Replace("- proto: Table", "- proto: ''"), (capture, project, bindings, root) =>
        {
            project = Project(LayoutProjectSpec(project, root.Bytes));
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            WithRoomCopyTransaction((frameUid, allocations) =>
            {
                var callbacks = Pair.Server.System<KsProcgenRoomCopyTestSystem>(); var calls = 0;
                var firstUid = EntityUid.Invalid;
                callbacks.StartupAction = uid =>
                {
                    calls++;
                    if (firstUid == EntityUid.Invalid) firstUid = uid;
                    if (calls == 4) SEntMan.GetComponent<KsProcgenMapReferenceProbeComponent>(firstUid).Target = EntityUid.Invalid;
                };
                try
                {
                    Assert.That(Pair.Server.System<KsProcgenLayoutInstantiationSystem>().TryInstantiate(project, "Area", source, extraction!,
                        frameUid, allocations, 32, out var layout, out issue,
                        budgets: new() { Packing = new() { PreferredPrefabCoveragePercent = 100 } }), Is.False);
                    Assert.That(calls, Is.EqualTo(4)); Assert.That(layout, Is.Null);
                    Assert.That(issue?.Code, Is.EqualTo("RoomInstantiationReferenceDrift"));
                }
                finally { callbacks.StartupAction = null; }
            });
        }));
    }

    [Test]
    public async Task LayoutReferenceAllowanceIsFrozenAndSharedAcrossInitialAndFinalAudits()
    {
        await AssertOnServer(() => WithSource(CopySource().Replace("- proto: Table", "- proto: ''"), (capture, project, bindings, root) =>
        {
            project = Project(LayoutProjectSpec(project, root.Bytes));
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var system = Pair.Server.System<KsProcgenLayoutInstantiationSystem>();
            Assert.That(system.TryPrepare(project, "Area", source, extraction!, 32, out var zeroPlan, out issue,
                budgets: new() { MaximumReferenceReadbackWork = 0 }), Is.False);
            Assert.That(zeroPlan, Is.Null); Assert.That(issue?.Code, Is.EqualTo("LayoutInstantiationReferenceBudget"));
            var used = 0;
            WithRoomCopyTransaction((frameUid, allocations) =>
            {
                Assert.That(system.TryInstantiate(project, "Area", source, extraction!, frameUid, allocations, 32,
                    out var layout, out issue), Is.True, issue?.ToString());
                used = layout!.ReferenceReadbackWork;
                Assert.That(used, Is.GreaterThan(0));
            });
            foreach (var maximum in new[] { used, used - 1 })
            {
                var budgets = new KsProcgenLayoutInstantiationBudgets { MaximumReferenceReadbackWork = maximum };
                Assert.That(system.TryPrepare(project, "Area", source, extraction!, 32, out var plan, out issue, budgets: budgets), Is.True, issue?.ToString());
                Assert.That(plan!.MaximumReferenceReadbackWork, Is.EqualTo(maximum));
                budgets.Packing.PreferredPrefabCoveragePercent = 100;
                WithRoomCopyTransaction((frameUid, allocations) =>
                {
                    Assert.That(system.TryInstantiatePrepared(plan, frameUid, allocations, 32, out var layout, out issue),
                        Is.EqualTo(maximum == used), issue?.ToString());
                    if (maximum != used)
                    { Assert.That(layout, Is.Null); Assert.That(issue?.Code, Is.EqualTo("RoomInstantiationReferenceBudget")); }
                });
            }
        }));
    }

    [Test]
    public async Task ReferenceReadbackHonorsExactShortAndZeroCumulativeWorkAllowances()
    {
        await AssertOnServer(() => WithSource(CopySource(container: true), (capture, project, bindings, unusedRoot) =>
        {
            var spec = project.CopySpec(); spec.Layouts!.Rooms["Room"].Cells = new() { new(1, 0) }; project = Project(spec);
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            WithRoomCopyTransaction((frameUid, allocations) =>
            {
                var copier = Pair.Server.System<KsProcgenRoomInstantiationSystem>();
                Assert.That(copier.TryInstantiate(extraction!, "Room", frameUid, default, 0, allocations, 32, out var members, out issue), Is.True, issue?.ToString());
                var measured = new KsProcgenReferenceReadbackWork();
                Assert.That(copier.VerifyGraph(extraction!, "Room", frameUid, default, 0, members!, out issue, referenceWork: measured), Is.True, issue?.ToString());
                Assert.That(measured.Used, Is.GreaterThan(0));
                var exact = new KsProcgenReferenceReadbackWork(maximum: measured.Used);
                Assert.That(copier.VerifyGraph(extraction!, "Room", frameUid, default, 0, members!, out issue, referenceWork: exact), Is.True, issue?.ToString());
                foreach (var maximum in new[] { 0, measured.Used - 1 })
                {
                    var shortWork = new KsProcgenReferenceReadbackWork(maximum: maximum);
                    Assert.That(copier.VerifyGraph(extraction!, "Room", frameUid, default, 0, members!, out issue, referenceWork: shortWork), Is.False);
                    Assert.That(issue?.Code, Is.EqualTo("RoomInstantiationReferenceBudget"));
                    Assert.That(shortWork.Used, Is.LessThanOrEqualTo(maximum));
                }
            });
        }));
    }
}
