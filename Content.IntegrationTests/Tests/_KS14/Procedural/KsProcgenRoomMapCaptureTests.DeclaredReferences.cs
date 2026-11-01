#nullable enable
using System;
using System.Linq;
using Content.Server._KS14.Procedural;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

public sealed class KsProcgenSilentReferenceValidator : ITypeValidator<EntityUid, ValueDataNode>
{
    public ValidationNode Validate(ISerializationManager serializationManager, ValueDataNode node,
        IDependencyCollection dependencies, ISerializationContext? context = null) => new ValidatedValueNode(node);
}

public abstract partial class KsProcgenShadowReferenceBaseComponent : Component
{
    [DataField("target")] public EntityUid BaseTarget;
}

[RegisterComponent]
public sealed partial class KsProcgenShadowReferenceProbeComponent : KsProcgenShadowReferenceBaseComponent
{
    [DataField("target")] public EntityUid Target;
}

[DataDefinition]
public sealed partial class KsProcgenIncludedReferenceData
{
    [DataField] public EntityUid Target { get; set; }
}

[RegisterComponent]
public sealed partial class KsProcgenIncludedReferenceProbeComponent : Component
{
    [IncludeDataField] public KsProcgenIncludedReferenceData Links = new();
}

public sealed partial class KsProcgenRoomMapCaptureTests
{
    [TestCase("L")] [TestCase("Four")]
    public async Task UnverifiedSourceSchemasExcludeWholeAlternativesBeforeAnyNativeWrite(string compatible)
    {
        var yaml = CopySource().Replace("- proto: Table", "- proto: ''") +
            "- proto: ''\n  entities:\n  - uid: 30\n    components:\n    - type: Transform\n      parent: 1\n      pos: 0.25,1.25\n" +
            "    - type: KsProcgenMapReferenceProbe\n      silentTarget: 30\n";
        await AssertOnServer(() => WithSource(yaml, (capture, project, bindings, root) =>
        {
            var spec = LayoutProjectSpec(project, root.Bytes);
            spec.Layouts!.Families["Choice"].AllowedQuarterTurns = new() { 0 };
            spec.Layouts.Rooms[compatible == "L" ? "Other" : "Room"].SourceOrigin = new(0, 1);
            project = Project(spec); var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var system = Pair.Server.System<KsProcgenLayoutInstantiationSystem>(); var before = SEntMan.GetEntities().ToHashSet();
            Assert.That(system.TryPrepare(project, "Area", source, extraction!, 32, out var plan, out issue,
                budgets: new() { Packing = new() { PreferredPrefabCoveragePercent = compatible == "L" ? 100 : 75 } }), Is.True, issue?.ToString());
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
            Assert.That(plan!.Eligibility.Rejected, Has.Count.EqualTo(1));
            Assert.That(plan.Eligibility.Rejected[0].Reason, Is.EqualTo("RoomInstantiationUninspectedComponent"));
            WithRoomCopyTransaction((frameUid, allocations) =>
            {
                Assert.That(system.TryInstantiatePrepared(plan, frameUid, allocations, 32, out var layout, out issue), Is.True, issue?.ToString());
                Assert.That(layout!.Rooms.Select(room => room.OptionId).Distinct(), Is.EqualTo(new[] { compatible }));
                Assert.That(layout.Rooms, Has.Count.EqualTo(compatible == "L" ? 3 : 4));
                Assert.That(layout.Rooms.SelectMany(room => room.Instance.Members.Keys), Does.Not.Contain(30));
            }, layFloor: false);
        }));
    }

    [TestCase("shadow")] [TestCase("include")]
    public async Task DeclaredAndRuntimeSchemasPreserveNativeShadowingAndIncludedAutoPropertyStorage(string kind)
    {
        var name = kind == "shadow" ? "KsProcgenShadowReferenceProbe" : "KsProcgenIncludedReferenceProbe";
        var yaml = CopySource().Replace("      nested: {2: [10, 2]}\n", "      nested: {2: [10, 2]}\n    - type: " + name + "\n      target: 2\n");
        await AssertOnServer(() => WithSource(yaml, (capture, project, bindings, unusedRoot) =>
        {
            var spec = project.CopySpec(); spec.Layouts!.Rooms["Room"].Cells = new() { new(1, 0) }; project = Project(spec);
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            Assert.That(extraction!.Rooms.Single().Entities.Single(entity => entity.YamlUid == 10).UninspectedComponentTypes, Is.Empty);
            WithRoomCopyTransaction((frameUid, allocations) =>
            {
                var copier = Pair.Server.System<KsProcgenRoomInstantiationSystem>();
                Assert.That(copier.TryInstantiate(extraction, "Room", frameUid, default, 0, allocations, 32,
                    out var members, out issue), Is.True, issue?.ToString());
                if (kind == "shadow")
                {
                    var probe = SEntMan.GetComponent<KsProcgenShadowReferenceProbeComponent>(members![10]);
                    Assert.That(probe.Target, Is.EqualTo(members[2]));
                    probe.BaseTarget = EntityUid.Invalid;
                }
                else Assert.That(SEntMan.GetComponent<KsProcgenIncludedReferenceProbeComponent>(members![10]).Links.Target, Is.EqualTo(members[2]));
                Assert.That(copier.VerifyGraph(extraction, "Room", frameUid, default, 0, members!, out issue), Is.True, issue?.ToString());
                if (kind == "shadow") SEntMan.GetComponent<KsProcgenShadowReferenceProbeComponent>(members![10]).Target = EntityUid.Invalid;
                else SEntMan.GetComponent<KsProcgenIncludedReferenceProbeComponent>(members![10]).Links.Target = EntityUid.Invalid;
                Assert.That(copier.VerifyGraph(extraction, "Room", frameUid, default, 0, members!, out issue), Is.False);
                Assert.That(issue?.Code, Is.EqualTo("RoomInstantiationReferenceDrift"));
            });
        }));
    }

    [TestCase("silentTarget: 11")] [TestCase("silentTarget: 99999")]
    public async Task DeclaredReferenceSchemaRejectsValidatorsThatNeverReportTheirTypedFields(string field)
    {
        await AssertOnServer(() => WithSource(GridYaml() + ReferencedRows("      " + field + "\n"), (capture, project, bindings, unusedRoot) =>
        {
            var spec = project.CopySpec(); spec.Layouts!.Rooms["Room"].Cells = new() { new(1, 0) }; project = Project(spec);
            var source = Capture(capture, project, bindings);
            Assert.That(capture.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var owner = extraction!.Rooms.Single().Entities.Single(entity => entity.YamlUid == 10);
            Assert.That(owner.UninspectedComponentTypes, Does.Contain("KsProcgenMapReferenceProbe"));
            WithRoomCopyTransaction((frameUid, allocations) =>
            {
                var before = SEntMan.GetEntities().ToHashSet();
                Assert.That(Pair.Server.System<KsProcgenRoomInstantiationSystem>().TryInstantiate(extraction, "Room", frameUid,
                    default, 0, allocations, 32, out var members, out issue), Is.False);
                Assert.That(members, Is.Null); Assert.That(issue?.Code, Is.EqualTo("RoomInstantiationUninspectedComponent"));
                Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before)); Assert.That(allocations.Count, Is.EqualTo(2));
            });
        }));
    }
}
