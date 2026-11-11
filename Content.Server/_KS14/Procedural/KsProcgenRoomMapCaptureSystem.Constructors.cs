using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomMapCaptureSystem
{
    private bool TryCaptureSourceConstructors(SourceEntity entity, IReadOnlySet<string> required,
        KsProcgenPrototypeManifest definitions, EntityWork work, CancellationToken cancellationToken,
        out IReadOnlyList<KsProcgenMapComponentOverride> images, out IReadOnlyDictionary<string, MappingDataNode> fields,
        out IReadOnlyList<string> gaps, out KsProcgenIssue? issue)
    {
        images = []; fields = new Dictionary<string, MappingDataNode>(StringComparer.Ordinal); gaps = []; issue = null;
        var captured = new List<KsProcgenMapComponentOverride>();
        var mappings = new Dictionary<string, MappingDataNode>(StringComparer.Ordinal);
        var uninspected = new List<string>();
        foreach (var name in required.Except(entity.DefaultComponentTypes, StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!work.Spend()) return EntityBudget(out issue);
            if (Factory.IsIgnored(name)) continue;
            if (!work.Constructors.TryGetValue(name, out var cached))
            {
                var remaining = work.Limits.MaximumDefaultImageCharacters - work.DefaultImageCharacters;
                if (remaining <= 0 || work.Used >= work.Limits.MaximumGraphWork)
                    return Reject("RoomEntityExtractionDefaultImageBudget", "Constructor capture exhausted its remaining input/work allowance.", out issue);
                var limits = definitions.Limits with
                {
                    MaximumCharacters = remaining,
                    MaximumDepth = work.Limits.MaximumOverrideDepth,
                    MaximumTraversalNodesPerImage = work.Limits.MaximumGraphWork - work.Used,
                };
                bool Spend() { cancellationToken.ThrowIfCancellationRequested(); return work.Spend(); }
                void Traverse(int amount)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!work.SpendMany(amount)) throw new KsProcgenCapturedPrototypeException("RoomEntityExtractionGraphBudget");
                }
                if (!_definitions.TryCaptureConstructorDefaults(name, limits, Spend, Traverse, out var constructor, out var failure,
                        cancellationToken: cancellationToken))
                {
                    if (cancellationToken.IsCancellationRequested || failure!.Code.EndsWith("Cancelled", StringComparison.Ordinal) ||
                        failure.Code.EndsWith("Budget", StringComparison.Ordinal))
                    { issue = failure; return false; }
                    work.Constructors.Add(name, null);
                }
                else
                {
                    var length = constructor!.Image.CanonicalBody.Length;
                    // Retain the canonical body and decode one private reusable mapping. Count
                    // both inputs; subsequent effective-image traversals have their own visits.
                    if ((long) length * 2 > remaining)
                        return Reject("RoomEntityExtractionDefaultImageBudget", "Constructor image admission/decoding exceeds its cumulative allowance.", out issue);
                    work.DefaultImageCharacters += length * 2;
                    if (!KsProcgenPrototypeManifestSystem.TryDecodeCanonicalBody(constructor.Image.CanonicalBody, limits,
                            out var node, out var code, cancellationToken: cancellationToken) || node is not MappingDataNode mapping ||
                        !mapping.TryGet<ValueDataNode>("type", out var type) || type.Value != name)
                        return Reject(code ?? "RoomEntityConstructorIdentity", "Constructor image identities must match their registration.", out issue);
                    mapping.Remove("type");
                    cached = (constructor, mapping);
                    work.Constructors.Add(name, cached);
                }
            }
            if (cached is not { } value) { uninspected.Add(name); continue; }
            captured.Add(value.Capture.Image);
            mappings.Add(name, value.Fields);
        }
        images = captured.AsReadOnly(); fields = mappings; gaps = uninspected.AsReadOnly();
        return true;
    }
}
