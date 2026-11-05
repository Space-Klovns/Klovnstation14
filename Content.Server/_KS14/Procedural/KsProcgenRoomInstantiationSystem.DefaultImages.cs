using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomInstantiationSystem
{
    /// <summary>
    /// Decode fresh private component mappings from the manifest that owns their capture receipts.
    /// Never serialize temporary blueprints back into new, separately inspected default images.
    /// </summary>
    private bool TryReadDefaultImages(KsProcgenPrototypeBody body, KsProcgenPrototypeManifestLimits limits,
        out Dictionary<string, MappingDataNode> defaults, out KsProcgenIssue? issue,
        CancellationToken cancellationToken)
    {
        defaults = new(StringComparer.Ordinal); issue = null;
        cancellationToken.ThrowIfCancellationRequested();
        if (!KsProcgenPrototypeManifestSystem.TryDecodeCanonicalBody(body.CanonicalBody, limits, out var node, out var code) ||
            node is not MappingDataNode root || !root.TryGet<ValueDataNode>("id", out var id) || id.Value != body.PrototypeId ||
            !root.TryGet<SequenceDataNode>("components", out var components))
            return Reject(code ?? "RoomInstantiationDefaultImage", "Captured entity defaults require their complete identified component registry.", out issue);
        foreach (var entry in components)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry is not MappingDataNode component || !component.TryGet<ValueDataNode>("type", out var name) ||
                string.IsNullOrEmpty(name.Value) || !Factory.TryGetRegistration(name.Value, out _) && !Factory.IsIgnored(name.Value) ||
                !defaults.TryAdd(name.Value, KsProcgenTaggedMapping.WithoutType(component)))
                return Reject("RoomInstantiationDefaultImage", "Captured default component names must be unique and registered or intentionally ignored.", out issue);
        }
        return true;
    }
}
