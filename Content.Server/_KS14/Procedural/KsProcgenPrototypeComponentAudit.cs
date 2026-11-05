using System.Linq;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

/// <summary>
/// Scoped native membership audit from frozen metadata. Decodes each requested prototype once;
/// never reconstructs components, serializes a live entity or invokes authored property getters.
/// </summary>
internal sealed class KsProcgenPrototypeComponentAudit(KsProcgenPrototypeManifest manifest,
    IEntityManager entities, IComponentFactory factory, KsProcgenReferenceReadbackWork? work = null)
{
    private readonly KsProcgenReferenceReadbackWork _work = work ?? new(maximum: 4_194_304);
    private readonly Dictionary<string, string[]> _components = new(StringComparer.Ordinal);

    internal string? Inspect(string prototypeId, EntityUid memberUid)
    {
        if (!_work.Spend()) return "CapturedComponentMembershipBudget";
        if (!_components.TryGetValue(prototypeId, out var names))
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
            foreach (var (name, enabled) in components)
            {
                if (string.IsNullOrEmpty(name) || enabled is not ValueDataNode flag || flag.Value is not ("true" or "false"))
                    return "CapturedComponentMembershipUnsupported";
            }
            names = components.Keys.OrderBy(name => name, StringComparer.Ordinal).ToArray();
            _components.Add(prototypeId, names);
        }
        foreach (var name in names)
        {
            if (!_work.Spend()) return "CapturedComponentMembershipBudget";
            if (!factory.TryGetRegistration(name, out var registration))
            {
                if (factory.IsIgnored(name)) continue;
                return "CapturedComponentRegistrationDrift";
            }
            if (!entities.TryGetComponent(memberUid, registration.Idx, out var component) || component.Deleted)
                return "CapturedComponentMissing";
        }
        return null;
    }
}
