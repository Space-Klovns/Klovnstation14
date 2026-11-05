#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using Content.Server._KS14.Procedural;
using Content.Server._KS14.Procedural.Authoring;
using Content.Server._KS14.Procedural.Editor;
using Content.Shared._KS14.Procedural;
using Content.Shared.Maps;
using Robust.Shared.ContentPack;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

[TestOf(typeof(KsProcgenProjectLibrarySystem))]
public sealed class KsProcgenProjectLibraryTests : KsProcgenGameTest
{
    [Test]
    public async Task DeclarationRoundtripRetainsExactSourceAndCannotAuthorizeGeneration()
    {
        await AssertOnServer(() =>
        {
            var library = Pair.Server.System<KsProcgenProjectLibrarySystem>();
            var documents = Pair.Server.System<KsProcgenAuthoredDocumentSystem>();
            var project = Project();
            Assert.That(documents.TryExportProject(project, out var exported, out var issue), Is.True, message: issue?.ToString());
            var bytes = Encoding.UTF8.GetBytes("# retain mapper notes\r\n" + exported!.CopyText());
            Assert.That(documents.TryCapture(bytes, out var source, out issue), Is.True, message: issue?.ToString());
            string? key = null;
            try
            {
                Assert.That(library.TrySaveSource(source!, out key, out issue), Is.True, message: issue?.ToString());
                Assert.That(library.TryLoad(key!, out var restored, out var restoredSource, out issue), Is.True, message: issue?.ToString());
                Assert.That(restored!.DeclarationHash, Is.EqualTo(project.DeclarationHash));
                Assert.That(restoredSource!.CopyBytes(), Is.EqualTo(bytes));
                Assert.That(library.TryLoadForGeneration(key!, out restored, out var native, out var maps, out issue), Is.False);
                Assert.That(issue?.Code, Is.EqualTo("ProjectGenerationNativeClosureRequired"));
                Assert.That(restored, Is.Null); Assert.That(native, Is.Null); Assert.That(maps, Is.Null);
            }
            finally { Delete(key); }
        });
    }

    [TestCase("source", "ProjectSourceDrift")]
    [TestCase("identity", "ProjectDeclarationDrift")]
    [TestCase("schema", "InvalidProjectFile")]
    public async Task CorruptDeclarationReturnsNoPartialArtifacts(string corruption, string expectedCode)
    {
        await AssertOnServer(() =>
        {
            var library = Pair.Server.System<KsProcgenProjectLibrarySystem>();
            string? key = null;
            try
            {
                Assert.That(library.TrySave(Project(), out key, out var issue), Is.True, message: issue?.ToString());
                Rewrite(key!, envelope =>
                {
                    if (corruption == "source") envelope["SourceSha256"] = "incorrect";
                    else if (corruption == "identity") envelope["Revision"] = 999;
                    else envelope["SchemaVersion"] = 3;
                });
                Assert.That(library.TryLoad(key!, out var project, out var source, out issue), Is.False);
                Assert.That(issue?.Code, Is.EqualTo(expectedCode));
                Assert.That(project, Is.Null); Assert.That(source, Is.Null);
            }
            finally { Delete(key); }
        });
    }

    [Test]
    public async Task NativeArchiveRoundtripRetainsCapturedClosureAndRequiresAwareLoader()
    {
        await AssertOnServer(() =>
        {
            var library = Pair.Server.System<KsProcgenProjectLibrarySystem>();
            var project = Project();
            Assert.That(Pair.Server.System<KsProcgenPrototypeManifestSystem>().TryCapture(
                KsProcgenPrototypeManifestSystem.ProjectCandidateEntityIds(project),
                KsProcgenPrototypeManifestSystem.ProjectCandidateTileIds(project), out var captured, out var issue),
                Is.True, message: issue?.ToString());
            var before = SEntMan.GetEntities().ToHashSet();
            string? key = null;
            try
            {
                Assert.That(library.TrySaveWithSources(project, captured!, out key, out issue), Is.True, message: issue?.ToString());
                Assert.That(library.TryLoad(key!, out var declaration, out var source, out issue), Is.False);
                Assert.That(issue?.Code, Is.EqualTo("ProjectNativeSourcesRequired"));
                Assert.That(declaration, Is.Null); Assert.That(source, Is.Null);
                Assert.That(library.TryLoadWithSources(key!, out declaration, out source, out var restored, out issue),
                    Is.True, message: issue?.ToString());
                Assert.That(declaration!.DeclarationHash, Is.EqualTo(project.DeclarationHash));
                Assert.That(restored!.ContentHash, Is.EqualTo(captured!.ContentHash));
                Assert.That(restored.Bodies, Is.EqualTo(captured.Bodies));
                Assert.That(library.TryLoadForGeneration(key!, out declaration, out restored, out var maps, out issue),
                    Is.True, message: issue?.ToString());
                Assert.That(maps, Is.Null);
                Assert.That(restored!.ContentHash, Is.EqualTo(captured.ContentHash));
                Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
            }
            finally { Delete(key); }
        });
    }

    [Test]
    public async Task CancelledSaveAndLoadReturnNoArtifactsAndPreserveSavedRevision()
    {
        await AssertOnServer(() =>
        {
            var library = Pair.Server.System<KsProcgenProjectLibrarySystem>();
            var project = Project();
            using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
            Assert.That(library.TrySave(project, out var cancelledKey, out _, cancellationToken: cancellation.Token), Is.False);
            Assert.That(cancelledKey, Is.Null);
            string? key = null;
            try
            {
                Assert.That(library.TrySave(project, out key, out var issue), Is.True, message: issue?.ToString());
                Assert.That(library.TryLoad(key!, out var restored, out var source, out issue,
                    cancellationToken: cancellation.Token), Is.False);
                Assert.That(issue?.Code, Is.EqualTo("ProjectStorageCancelled"));
                Assert.That(restored, Is.Null); Assert.That(source, Is.Null);
                Assert.That(library.TryLoad(key!, out restored, out source, out issue), Is.True, message: issue?.ToString());
                Assert.That(restored!.DeclarationHash, Is.EqualTo(project.DeclarationHash));
            }
            finally { Delete(key); }
        });
    }

    [Test]
    public async Task NativeArchiveRetainsIndependentTraversalPolicyAndRejectsConsumerPolicyMismatch()
    {
        await AssertOnServer(() =>
        {
            var project = Project();
            var definitions = Pair.Server.System<KsProcgenPrototypeManifestSystem>();
            var library = Pair.Server.System<KsProcgenProjectLibrarySystem>();
            var limits = new KsProcgenPrototypeManifestLimits { MaximumTraversalNodesPerImage = 1_048_576 };
            Assert.That(definitions.TryCapture(KsProcgenPrototypeManifestSystem.ProjectCandidateEntityIds(project),
                KsProcgenPrototypeManifestSystem.ProjectCandidateTileIds(project), out var captured, out var issue, limits: limits),
                Is.True, message: issue?.ToString());
            string? key = null;
            try
            {
                Assert.That(library.TrySaveWithSources(project, captured!, out key, out issue), Is.True, message: issue?.ToString());
                Assert.That(library.TryLoadWithSources(key!, out _, out _, out var restored, out issue), Is.True, message: issue?.ToString());
                Assert.That(restored!.Limits, Is.EqualTo(limits));
                Assert.That(restored.ContentHash, Is.EqualTo(captured!.ContentHash));
                Assert.That(definitions.TrySelectCandidates(restored, KsProcgenPrototypeManifestSystem.ProjectCandidateEntityIds(project),
                    KsProcgenPrototypeManifestSystem.ProjectCandidateTileIds(project), out var selected, out issue,
                    limits: new()), Is.False);
                Assert.That(issue?.Code, Is.EqualTo("CapturedPlanningLimitsMismatch")); Assert.That(selected, Is.Null);
            }
            finally { Delete(key); }
        });
    }

    [TestCase(false, false)] [TestCase(true, false)]
    [TestCase(false, true)] [TestCase(true, true)]
    public async Task NativeSourceAttachmentsRetainOwnedTextAndRejectChangedExpectedImages(bool corrupt, bool authoredParents)
    {
        await AssertOnServer(() =>
        {
            var project = Project();
            var definitions = Pair.Server.System<KsProcgenPrototypeManifestSystem>();
            var documents = Pair.Server.System<KsProcgenAuthoredDocumentSystem>();
            var library = Pair.Server.System<KsProcgenProjectLibrarySystem>();
            Assert.That(definitions.TryCapture(KsProcgenPrototypeManifestSystem.ProjectCandidateEntityIds(project),
                KsProcgenPrototypeManifestSystem.ProjectCandidateTileIds(project), out var native, out var issue),
                Is.True, message: issue?.ToString());
            var tile = native!.Bodies.Single(body => body.Kind == KsProcgenPrototypeBodyKind.Tile && body.PrototypeId == "FloorSteel");
            Assert.That(KsProcgenPrototypeManifestSystem.TryDecodeCanonicalBody(tile.CanonicalBody, native.Limits,
                out var node, out var code), Is.True, message: code);
            DataNode? inheritedName = null;
            if (authoredParents)
            {
                var root = (MappingDataNode) node!;
                inheritedName = root["name"].Copy();
                root.Remove("name");
            }
            var bytes = Encoding.UTF8.GetBytes("# owned resolved tile input\r\n" + node!.ToString());
            Assert.That(documents.TryCapture(bytes, out var source, out issue), Is.True, message: issue?.ToString());
            KsProcgenPrototypeManifest? bound;
            if (authoredParents)
            {
                var declarations = new List<KsProcgenAuthoredPrototypeDeclaration> { new("tile", "FloorSteel", source!) };
                foreach (var parent in SProtoMan.Index(new ProtoId<ContentTileDefinition>("FloorSteel")).Parents!)
                {
                    Assert.That(documents.TryCapture(Encoding.UTF8.GetBytes("# owned parent\nid: " + parent + "\nabstract: true\nname: before-overlay\n"),
                        out var parentSource, out issue), Is.True, message: issue?.ToString());
                    var overlay = new MappingDataNode { { "id", new ValueDataNode(parent) }, { "name", inheritedName!.Copy() } };
                    Assert.That(documents.TryCapture(Encoding.UTF8.GetBytes("# owned overlay\n" + overlay),
                        out var overlaySource, out issue), Is.True, message: issue?.ToString());
                    declarations.Add(new("tile", parent, parentSource!, Overlays: new[] { overlaySource! }));
                }
                Assert.That(definitions.TryBindAuthoredSources(native, declarations, new[] { new KsProcgenPrototypeReference("tile", "FloorSteel") },
                    out bound, out issue), Is.True, message: issue?.ToString());
            }
            else Assert.That(definitions.TryBindResolvedSources(native, new[] { new KsProcgenResolvedPrototypeSourceRequest("tile", "FloorSteel", source!) },
                out bound, out issue), Is.True, message: issue?.ToString());
            string? key = null;
            var before = SEntMan.GetEntities().ToHashSet();
            try
            {
                Assert.That(library.TrySaveWithSources(project, bound!, out key, out issue), Is.True, message: issue?.ToString());
                if (corrupt) Rewrite(key!, envelope => envelope["NativeInputs"]!["Sources"]![0]!["Body"] = Convert.ToBase64String(Encoding.UTF8.GetBytes("changed")));
                Assert.That(library.TryLoadWithSources(key!, out var restoredProject, out var restoredSource, out var restored, out issue),
                    Is.EqualTo(!corrupt), message: issue?.ToString());
                if (corrupt)
                {
                    Assert.That(issue?.Code, Is.EqualTo("ProjectNativeSourceImageDrift"));
                    Assert.That(restoredProject, Is.Null); Assert.That(restoredSource, Is.Null); Assert.That(restored, Is.Null);
                }
                else
                {
                    Assert.That(restored!.ResolvedSources.Single().Source.CopyBytes(), Is.EqualTo(bound!.ResolvedSources.Single().Source.CopyBytes()));
                    Assert.That(restored.ContentHash, Is.EqualTo(bound!.ContentHash));
                    Assert.That(restored.ResolvedSources.Single().NativeDeclarationProvenanceVerified, Is.False);
                    if (authoredParents)
                    {
                        var recipe = restored.ResolvedSources.Single().AuthoredSet!;
                        Assert.That(recipe.ContentHash, Is.EqualTo(bound.ResolvedSources.Single().AuthoredSet!.ContentHash));
                        Assert.That(recipe.Declarations.Single(row => row.PrototypeId == "FloorSteel").Source.CopyBytes(), Is.EqualTo(bytes));
                        Assert.That(recipe.Declarations.Count, Is.GreaterThan(1));
                        Assert.That(recipe.Declarations.Where(row => row.PrototypeId != "FloorSteel")
                            .All(row => row.Overlays!.Single().CopyText().StartsWith("# owned overlay\n")), Is.True);
                    }
                }
                Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
            }
            finally { Delete(key); }
        });
    }

    private KsProcgenProject Project()
    {
        var spec = new KsProcgenProjectSpec
        {
            DocumentId = "StoredFixture", Revision = 7,
            Areas = new() { ["Area"] = new() { Theme = "KsProcgenSimpleOffice", Request = new()
                { RequestId = "Area", Seed = 12, Shape = new() { Cells = new() { new(0, 0), new(1, 0), new(2, 0) } } } } },
        };
        Assert.That(KsProcgenProject.TryCapture(SProtoMan, spec, out var project, out var issue), Is.True, message: issue?.ToString());
        return project!;
    }

    private void Rewrite(string key, Action<JsonObject> mutate)
    {
        var files = Pair.Server.ResolveDependency<IResourceManager>().UserData;
        JsonObject envelope;
        using (var input = files.OpenRead(Path(key))) envelope = JsonNode.Parse(input)!.AsObject();
        mutate(envelope);
        using var output = files.Open(Path(key), FileMode.Truncate, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(output);
        writer.Write(envelope.ToJsonString());
    }

    private void Delete(string? key)
    {
        if (key != null) Pair.Server.ResolveDependency<IResourceManager>().UserData.Delete(Path(key));
    }

    private static ResPath Path(string key)
    {
        Assert.That(Guid.TryParseExact(key, "N", out var id) && id != Guid.Empty, Is.True);
        return new ResPath("/Procgen/Projects/" + key + ".json");
    }
}
