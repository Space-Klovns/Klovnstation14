using System.IO;
using System.Text;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Serialization.Markdown;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace Content.Server._KS14.Procedural.Authoring;

/// <summary>Bounded source capture, with no native prototype mutation, hooks or world allocation.</summary>
public sealed partial class KsProcgenAuthoredDocumentSystem : EntitySystem
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public bool TryCapture(byte[] source, out KsProcgenAuthoredDocument? document, out KsProcgenIssue? issue,
        KsProcgenAuthoredDocumentLimits? limits = null, CancellationToken cancellationToken = default)
    {
        document = null; issue = null; limits ??= new();
        if (source == null || !Valid(limits) || source.Length is < 1 || source.Length > limits.MaximumBytes)
        { issue = new("AuthoredSourceByteBudget", "Source bytes and capture limits must be bounded."); return false; }
        var owned = (byte[]) source.Clone();
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var text = Utf8.GetString(owned);
            var parser = new Parser(new StringReader(text));
            var depth = 0; var documents = 0; var nodes = 0; var semanticTags = false;
            while (parser.MoveNext())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var current = parser.Current;
                if (current is AnchorAlias || current is NodeEvent anchored && !anchored.Anchor.IsEmpty)
                { issue = new("UnsupportedAuthoredSourceAlias", "Authored source capture does not expand anchors or aliases."); return false; }
                if (current is DocumentStart && ++documents > 1)
                { issue = new("InvalidAuthoredSourceDocument", "One source document is required."); return false; }
                if (current is NodeEvent node)
                {
                    if (++nodes > limits.MaximumNodes)
                    { issue = new("AuthoredSourceNodeBudget", "Source nodes exceed their capture allowance."); return false; }
                    semanticTags |= !node.Tag.IsEmpty && !node.Tag.IsNonSpecific;
                }
                if (current is MappingStart or SequenceStart)
                {
                    if (++depth > limits.MaximumDepth)
                    { issue = new("AuthoredSourceDepthBudget", "Source nesting exceeds its capture allowance."); return false; }
                }
                else if (current is MappingEnd or SequenceEnd) depth--;
                if (current is Scalar scalar && scalar.Value.Length > limits.MaximumScalarCharacters)
                { issue = new("AuthoredSourceScalarBudget", "A source scalar exceeds its capture allowance."); return false; }
            }
            if (documents != 1 || depth != 0)
            { issue = new("InvalidAuthoredSourceDocument", "One complete source document is required."); return false; }
            var yaml = new YamlStream();
            yaml.Load(new StringReader(text));
            cancellationToken.ThrowIfCancellationRequested();
            if (yaml.Documents.Count != 1)
            { issue = new("InvalidAuthoredSourceDocument", "One source document is required."); return false; }
            // Unlike the event-parser mapping, this public representation retains key-tag nodes.
            var root = yaml.Documents[0].RootNode.ToDataNode();
            if (!KsProcgenPrototypeManifestSystem.TryCanonicalBody(root, CanonicalLimits(limits), out var canonical,
                    out var code, out _, out _))
            { issue = new(code!, "Source canonical projection exceeded its capture allowance."); return false; }
            cancellationToken.ThrowIfCancellationRequested();
            document = new(owned, canonical!, limits, nodes, semanticTags);
            return true;
        }
        catch (OperationCanceledException)
        { issue = new("AuthoredSourceCancelled", "Source capture was cancelled."); return false; }
        catch (Exception exception) when (exception is YamlException or DecoderFallbackException or EncoderFallbackException or
                                          ArgumentException or NotSupportedException or InvalidOperationException)
        { issue = new("InvalidAuthoredSource", "Source must be valid bounded UTF-8 YAML with scalar mapping keys."); return false; }
    }

    private static bool Valid(KsProcgenAuthoredDocumentLimits limits) => limits.MaximumBytes is >= 1 and <= 16_777_216 &&
        limits.MaximumNodes is >= 1 and <= 1_048_576 && limits.MaximumDepth is >= 1 and <= 128 &&
        limits.MaximumScalarCharacters is >= 1 and <= 1_048_576 && limits.MaximumCanonicalCharacters is >= 1 and <= 16_777_216;

    private static KsProcgenPrototypeManifestLimits CanonicalLimits(KsProcgenAuthoredDocumentLimits limits) => new()
    { MaximumNodes = limits.MaximumNodes, MaximumCharacters = limits.MaximumCanonicalCharacters, MaximumDepth = limits.MaximumDepth };
}
