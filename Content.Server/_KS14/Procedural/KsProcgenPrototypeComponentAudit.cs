using System.Linq;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

/// <summary>
/// Scoped native membership and network-flag audit from frozen metadata. Decodes each prototype once;
/// never reconstructs components, serializes a live entity or invokes authored property getters.
/// </summary>
internal sealed class KsProcgenPrototypeComponentAudit(KsProcgenPrototypeManifest manifest,
    IEntityManager entities, IComponentFactory factory, KsProcgenReferenceReadbackWork? work = null)
{
    private readonly KsProcgenReferenceReadbackWork _work = work ?? new(maximum: 4_194_304);
    private sealed record CapturedComponent(string Name, bool NetSyncEnabled);
    private readonly Dictionary<string, CapturedComponent[]> _components = new(StringComparer.Ordinal);

    internal string? Inspect(string prototypeId, EntityUid memberUid)
    {
        if (!_work.Spend()) return "CapturedComponentMembershipBudget";
        if (!_components.TryGetValue(prototypeId, out var captured))
        {
            var body = manifest.Bodies.FirstOrDefault(body =>
                body.Kind == KsProcgenPrototypeBodyKind.Entity && body.PrototypeId == prototypeId);
            if (body == null) return "UncapturedComponentMembership";
            if (!KsProcgenPrototypeManifestSystem.TryDecodeCanonicalBody(body.CanonicalMetadata, manifest.Limits,
                    out var decoded, out _) || decoded is not MappingDataNode metadata ||
                !metadata.TryGet<MappingDataNode>("componentNetSync", out var components) ||
                components.Count > manifest.Limits.MaximumComponentsPerEntity)
                return "CapturedComponentMembershipUnsupported";
            if (!_work.Spend(amount: components.Count)) return "CapturedComponentMembershipBudget";
            var capturedComponents = new List<CapturedComponent>(components.Count);
            foreach (var (name, enabled) in components)
            {
                if (string.IsNullOrEmpty(name) || enabled is not ValueDataNode { IsNull: false } flag || flag.Value is not ("true" or "false"))
                    return "CapturedComponentMembershipUnsupported";
                capturedComponents.Add(new(name, flag.Value == "true"));
            }
            captured = capturedComponents.OrderBy(component => component.Name, StringComparer.Ordinal).ToArray();
            _components.Add(prototypeId, captured);
        }
        var networkIssue = KsProcgenNativeNetworkAudit.Capture(entities, memberUid, _work, out var network);
        if (networkIssue != null) return "Captured" + networkIssue;
        foreach (var expected in captured)
        {
            if (!_work.Spend()) return "CapturedComponentMembershipBudget";
            if (!factory.TryGetRegistration(expected.Name, out var registration))
            {
                if (factory.IsIgnored(expected.Name)) continue;
                return "CapturedComponentRegistrationDrift";
            }
            if (!entities.TryGetComponent(memberUid, registration.Idx, out var component) || component.Deleted)
                return "CapturedComponentMissing";
            networkIssue = network!.Inspect(registration, component, expected.NetSyncEnabled);
            if (networkIssue != null) return "Captured" + networkIssue;
        }
        return null;
    }
}
