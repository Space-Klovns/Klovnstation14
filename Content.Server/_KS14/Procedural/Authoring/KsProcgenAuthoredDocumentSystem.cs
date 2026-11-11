using System.IO;
using System.Text;
using System.Threading;
using Content.Shared._KS14.Procedural;
using YamlDotNet.Core;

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
            using var reader = new StringReader(text);
            if (!KsProcgenYamlDocumentReader.TryRead(reader, limits.MaximumNodes, limits.MaximumDepth,
                    limits.MaximumScalarCharacters, out var root, out var failure, out var nodes, out var semanticTags,
                    cancellationToken: cancellationToken))
            {
                var issueCode = failure switch
                {
                    KsProcgenYamlReadFailure.Alias => "UnsupportedAuthoredSourceAlias",
                    KsProcgenYamlReadFailure.NodeBudget => "AuthoredSourceNodeBudget",
                    KsProcgenYamlReadFailure.DepthBudget => "AuthoredSourceDepthBudget",
                    KsProcgenYamlReadFailure.ScalarBudget => "AuthoredSourceScalarBudget",
                    KsProcgenYamlReadFailure.Cancelled => "AuthoredSourceCancelled",
                    KsProcgenYamlReadFailure.KeyMetadata => "UnsupportedAuthoredSourceKeyMetadata",
                    KsProcgenYamlReadFailure.InvalidDocument => "InvalidAuthoredSourceDocument",
                    _ => "InvalidAuthoredSource",
                };
                issue = new(issueCode, "Source must be one bounded YAML document with unique scalar mapping keys and no anchors or aliases.");
                return false;
            }
            if (!KsProcgenPrototypeManifestSystem.TryCanonicalBody(root!, CanonicalLimits(limits), out var canonical,
                    out var code, out _, out _, cancellationToken: cancellationToken))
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
