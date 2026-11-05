#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Procedural;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

public sealed class KsProcgenHiddenReferenceValidator : ITypeValidator<EntityUid, ValueDataNode>
{
    public ValidationNode Validate(ISerializationManager serializationManager, ValueDataNode node,
        IDependencyCollection dependencies, ISerializationContext? context = null)
    {
        // Deliberately hide the typed observer's returned node from the validation graph.
        serializationManager.ValidateNode<EntityUid>(node, context: context);
        return new ValidatedValueNode(node);
    }
}

public sealed partial class KsProcgenRoomMapCaptureTests
{
    [Test]
    public async Task ReferenceLocationsPreserveFieldsDictionaryKeysRepeatedElementsAndExplicitInvalids()
    {
        var yaml = GridYaml().Replace("    - type: MapGrid", "    - type: Transform\n      parent: 50\n    - type: MapGrid") +
            ReferencedRows("      target: 11\n      networkTarget: invalid\n      mapTarget: 50\n" +
                "      nested: {11: [10, 10, 11]}\n      namedLinks: {'a/b~c': 11}\n      count: 99999\n      numberText: '99999'\n") +
            "- proto: ''\n  entities:\n  - uid: 50\n    components:\n    - type: Map\n";
        await AssertOnServer(() => WithSource(yaml, (system, project, bindings, root) =>
        {
            var spec = project.CopySpec(); spec.Layouts!.Rooms["Room"].Cells = new() { new(1, 0) }; project = Project(spec);
            var source = Capture(system, project, bindings);
            Assert.That(system.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var owner = extraction!.Rooms.Single().Entities.Single(entity => entity.YamlUid == 10);
            var locations = owner.ReferenceLocations.Where(location => location.ComponentType == "KsProcgenMapReferenceProbe").ToArray();
            KsProcgenMapReferenceLocation Slot(KsProcgenMapReferenceKind kind, int target, string path) => new("KsProcgenMapReferenceProbe", kind, target, path);
            Assert.That(locations, Is.EquivalentTo(new[]
            {
                Slot(KsProcgenMapReferenceKind.Entity, 11, "/v:target"),
                Slot(KsProcgenMapReferenceKind.NetworkEntity, 0, "/v:networkTarget"),
                Slot(KsProcgenMapReferenceKind.Map, 50, "/v:mapTarget"),
                Slot(KsProcgenMapReferenceKind.Entity, 11, "/v:nested/k:11"),
                Slot(KsProcgenMapReferenceKind.NetworkEntity, 10, "/v:nested/v:11/s:0"),
                Slot(KsProcgenMapReferenceKind.NetworkEntity, 10, "/v:nested/v:11/s:1"),
                Slot(KsProcgenMapReferenceKind.NetworkEntity, 11, "/v:nested/v:11/s:2"),
                Slot(KsProcgenMapReferenceKind.Entity, 11, "/v:namedLinks/v:a~1b~0c"),
            }));
            Assert.That(owner.UninspectedComponentTypes, Is.Empty);
            Assert.That(owner.References.Any(reference => reference.TargetYamlUid == 0), Is.False);
            var readOnly = (IList<KsProcgenMapReferenceLocation>) owner.ReferenceLocations;
            Assert.That(readOnly.IsReadOnly, Is.True);
            Assert.Throws<NotSupportedException>(() => readOnly.Clear());
            Assert.That(extraction.ComponentReferencesVerified || extraction.CopyReady, Is.False);
        }));
    }

    [Test]
    public async Task ReferencePathCharactersHaveAnExactCumulativeBudget()
    {
        await AssertOnServer(() => WithSource(GridYaml() + ReferencedRows("      nested: {11: [10, 10, 11]}\n"), (system, project, bindings, root) =>
        {
            var spec = project.CopySpec(); spec.Layouts!.Rooms["Room"].Cells = new() { new(1, 0) }; project = Project(spec);
            var source = Capture(system, project, bindings);
            Assert.That(system.TryExtractRoomEntities(project, source, out var baseline, out var issue), Is.True, issue?.ToString());
            var characters = baseline!.Rooms.SelectMany(room => room.Entities).SelectMany(entity => entity.ReferenceLocations).Sum(location => location.Path.Length);
            Assert.That(characters, Is.GreaterThan(0));
            Assert.That(baseline.ReferencePathCharacters, Is.EqualTo(characters));
            Assert.That(system.TryExtractRoomEntities(project, source, out var exact, out issue,
                limits: new() { MaximumReferencePathCharacters = characters }), Is.True, issue?.ToString());
            Assert.That(exact!.ContentHash, Is.EqualTo(baseline.ContentHash));
            Assert.That(system.TryExtractRoomEntities(project, source, out var rejected, out issue,
                limits: new() { MaximumReferencePathCharacters = characters - 1 }), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(issue?.Code, Is.EqualTo("RoomEntityReferencePathBudget"));
        }));
    }

    [Test]
    public async Task ReferenceLocationsChangeExtractionIdentityEvenWhenTargetSetsAreUnchanged()
    {
        await AssertOnServer(() => WithSource(GridYaml() + ReferencedRows("      target: 11\n"), (system, project, bindings, root) =>
        {
            var spec = project.CopySpec(); spec.Layouts!.Rooms["Room"].Cells = new() { new(1, 0) }; project = Project(spec);
            var source = Capture(system, project, bindings);
            Assert.That(system.TryExtractRoomEntities(project, source, out var original, out var issue), Is.True, issue?.ToString());
            var room = original!.Rooms.Single();
            var owner = room.Entities.Single(entity => entity.YamlUid == 10);
            var modified = new KsProcgenExtractedMapEntity(owner.YamlUid, owner.PrototypeId, owner.ParentYamlUid,
                owner.LocalPosition, owner.LocalRotationRadians, owner.GridPosition, owner.RoomPosition,
                owner.GridRotationRadians, owner.Anchored, owner.NoLocalRotation, owner.OverrideComponentTypes,
                owner.RemovedComponentTypes, owner.References, owner.UninspectedComponentTypes,
                componentOverrides: owner.ComponentOverrides,
                referenceLocations: owner.ReferenceLocations.Select(location => location with { Path = location.Path + "/s:0" }),
                requiredComponentTypes: owner.RequiredComponentTypes);
            var changed = new KsProcgenRoomEntityExtraction(original.SourceContentHash, original.Definitions,
                new[] { new KsProcgenExtractedRoomEntities(room.Room, room.Entities.Select(entity => entity.YamlUid == owner.YamlUid ? modified : entity)) },
                original.MaskCellProbes, original.GraphWork);
            Assert.That(modified.References, Is.EqualTo(owner.References));
            Assert.That(changed.ContentHash, Is.Not.EqualTo(original.ContentHash));
        }));
    }

    [Test]
    public async Task ValidatorsThatHideObservedReferenceSlotsRemainUninspected()
    {
        await AssertOnServer(() => WithSource(GridYaml() + ReferencedRows("      hiddenTarget: 11\n"), (system, project, bindings, root) =>
        {
            var spec = project.CopySpec(); spec.Layouts!.Rooms["Room"].Cells = new() { new(1, 0) }; project = Project(spec);
            var source = Capture(system, project, bindings);
            Assert.That(system.TryExtractRoomEntities(project, source, out var extraction, out var issue), Is.True, issue?.ToString());
            var owner = extraction!.Rooms.Single().Entities.Single(entity => entity.YamlUid == 10);
            Assert.That(owner.UninspectedComponentTypes, Does.Contain("KsProcgenMapReferenceProbe"));
            Assert.That(owner.ReferenceLocations.Any(location => location.ComponentType == "KsProcgenMapReferenceProbe"), Is.False);
            Assert.That(extraction.ComponentReferencesVerified || extraction.CopyReady, Is.False);
        }));
    }
}
