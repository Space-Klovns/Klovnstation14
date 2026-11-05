#nullable enable
using System.Linq;
using System.Text;
using System.Threading;
using Content.Server._KS14.Procedural;
using Content.Server._KS14.Procedural.Authoring;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Serialization.Markdown.Mapping;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

[TestOf(typeof(KsProcgenAuthoredDocumentSystem))]
public sealed class KsProcgenAuthoredDocumentTests : KsProcgenGameTest
{
    [Test]
    public async Task SourceOwnsExactBytesAndKeyTagsIndependentlyOfCallerBuffers()
    {
        await AssertOnServer(() =>
        {
            var documents = Pair.Server.System<KsProcgenAuthoredDocumentSystem>();
            const string text = "# retained comment\r\n!edge port: !payload value\r\n";
            var bytes = Encoding.UTF8.GetBytes(text);
            Assert.That(documents.TryCapture(bytes, out var document, out var issue), Is.True, message: issue?.ToString());
            bytes[0] = 0;
            var exported = document!.CopyBytes(); exported[0] = 0;
            Assert.That(document.CopyText(), Is.EqualTo(text));
            Assert.That(document.CopyBytes(), Is.EqualTo(Encoding.UTF8.GetBytes(text)));
            Assert.That(document.HasSemanticTags, Is.True);
            Assert.That(document.NativeDeclarationBindingVerified, Is.False);
            Assert.That(KsProcgenPrototypeManifestSystem.TryDecodeCanonicalBody(document.CanonicalBody, new(),
                out var node, out var code), Is.True, message: code);
            Assert.That(((MappingDataNode) node!).GetKeyNode("port").Tag, Is.EqualTo("!edge"));
            Assert.That(((MappingDataNode) node)["port"].Tag, Is.EqualTo("!payload"));
            Assert.That(documents.TryCapture(Encoding.UTF8.GetBytes("# different comment\n!edge port: !payload value\n"),
                out var equivalent, out issue), Is.True, message: issue?.ToString());
            Assert.That(equivalent!.CanonicalBody, Is.EqualTo(document.CanonicalBody));
            Assert.That(equivalent.CanonicalSha256, Is.EqualTo(document.CanonicalSha256));
            Assert.That(equivalent.SourceSha256, Is.Not.EqualTo(document.SourceSha256));
        });
    }

    [TestCase("utf8", "InvalidAuthoredSource")]
    [TestCase("alias", "UnsupportedAuthoredSourceAlias")]
    [TestCase("documents", "InvalidAuthoredSourceDocument")]
    [TestCase("key", "InvalidAuthoredSource")]
    public async Task InvalidSourceProducesNoPartialDocument(string kind, string expectedCode)
    {
        await AssertOnServer(() =>
        {
            var source = kind switch
            {
                "utf8" => new byte[] { 0xff, 0xfe },
                "alias" => Encoding.UTF8.GetBytes("key: &shared value\nother: *shared\n"),
                "documents" => Encoding.UTF8.GetBytes("---\na: 1\n---\nb: 2\n"),
                _ => Encoding.UTF8.GetBytes("? [one, two]\n: value\n"),
            };
            var before = SEntMan.GetEntities().ToHashSet();
            Assert.That(Pair.Server.System<KsProcgenAuthoredDocumentSystem>().TryCapture(source, out var document,
                out var issue), Is.False);
            Assert.That(document, Is.Null); Assert.That(issue?.Code, Is.EqualTo(expectedCode));
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        });
    }

    [TestCase("bytes")] [TestCase("nodes")] [TestCase("depth")]
    [TestCase("scalar")] [TestCase("canonical")]
    public async Task CaptureLimitsRejectWithoutReturningAnArtifact(string kind)
    {
        await AssertOnServer(() =>
        {
            var limits = new KsProcgenAuthoredDocumentLimits();
            limits = kind switch
            {
                "bytes" => limits with { MaximumBytes = 1 },
                "nodes" => limits with { MaximumNodes = 1 },
                "depth" => limits with { MaximumDepth = 1 },
                "scalar" => limits with { MaximumScalarCharacters = 1 },
                _ => limits with { MaximumCanonicalCharacters = 1 },
            };
            Assert.That(Pair.Server.System<KsProcgenAuthoredDocumentSystem>().TryCapture(
                Encoding.UTF8.GetBytes("key: [value]\n"), out var document, out var issue, limits: limits), Is.False);
            Assert.That(document, Is.Null); Assert.That(issue, Is.Not.Null);
        });
    }

    [Test]
    public async Task CancelledSourceCaptureAndTaggedTypedImportHaveNoWorldEffects()
    {
        await AssertOnServer(() =>
        {
            var documents = Pair.Server.System<KsProcgenAuthoredDocumentSystem>();
            var source = Encoding.UTF8.GetBytes("!untrusted {schemaVersion: 1, documentId: SourceFixture, revision: 0}\n");
            var before = SEntMan.GetEntities().ToHashSet();
            using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
            Assert.That(documents.TryCapture(source, out var cancelled, out var issue,
                cancellationToken: cancellation.Token), Is.False);
            Assert.That(cancelled, Is.Null); Assert.That(issue?.Code, Is.EqualTo("AuthoredSourceCancelled"));
            Assert.That(documents.TryCapture(source, out var captured, out issue), Is.True, message: issue?.ToString());
            Assert.That(documents.TryImportContent(captured!, out var draft, out issue), Is.False);
            Assert.That(draft, Is.Null); Assert.That(issue?.Code, Is.EqualTo("UnsupportedAuthoredContentTag"));
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        });
    }

    [Test]
    public async Task TypedDraftRoundtripPreservesLocalAssetsWithoutRegistration()
    {
        await AssertOnServer(() =>
        {
            const string packId = "OwnedSourceFixtureTiles";
            var spec = new KsProcgenContentDraftSpec
            {
                DocumentId = "OwnedSourceFixture", Revision = 7,
                Tiles = new() { [packId] = new() { Palettes = new() { new() { Id = "Primary", PrimaryTile = "FloorSteel" } } } },
            };
            Assert.That(KsProcgenContentDraft.TrySnapshot(spec, out var draft, out var issue), Is.True, message: issue?.ToString());
            var documents = Pair.Server.System<KsProcgenAuthoredDocumentSystem>();
            var before = SEntMan.GetEntities().ToHashSet();
            Assert.That(SProtoMan.HasIndex<KsProcgenTilePackPrototype>(packId), Is.False);
            Assert.That(documents.TryExportContent(draft!, out var source, out issue), Is.True, message: issue?.ToString());
            Assert.That(documents.TryImportContent(source!, out var restored, out issue), Is.True, message: issue?.ToString());
            Assert.That(restored!.DocumentId, Is.EqualTo(spec.DocumentId)); Assert.That(restored.Revision, Is.EqualTo(7));
            Assert.That(restored.CopySpec().Tiles[packId].Palettes.Single().PrimaryTile, Is.EqualTo("FloorSteel"));
            spec.Tiles[packId].Palettes[0].PrimaryTile = "NotATile";
            Assert.That(documents.TryMatchContent(draft!, restored, out issue), Is.True, message: issue?.ToString());
            Assert.That(SProtoMan.HasIndex<KsProcgenTilePackPrototype>(packId), Is.False);
            Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(before));
        });
    }
}
