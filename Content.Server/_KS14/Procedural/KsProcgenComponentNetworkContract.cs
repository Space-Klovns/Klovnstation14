using System.Linq;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown.Mapping;

namespace Content.Server._KS14.Procedural;

/// <summary>Capture final network declarations from private blueprints and authored images, never live members.</summary>
internal static class KsProcgenComponentNetworkContract
{
    internal static bool TryCapture(IEnumerable<string> required,
        IReadOnlyDictionary<string, bool> defaults, IReadOnlyDictionary<string, MappingDataNode> overrides,
        IComponentFactory factory, ISerializationManager serialization, Func<bool> spend,
        out IReadOnlyList<KsProcgenMapComponentNetwork> contract,
        IReadOnlyDictionary<string, MappingDataNode>? constructorDefaults = null)
    {
        var result = new List<KsProcgenMapComponentNetwork>();
        contract = [];
        foreach (var name in required.OrderBy(name => name, StringComparer.Ordinal))
        {
            if (!spend()) return false;
            if (!factory.TryGetRegistration(name, out var registration))
            {
                if (!factory.IsIgnored(name)) throw new InvalidOperationException("Captured component registration disappeared: " + name);
                continue;
            }
            bool enabled;
            if (overrides.TryGetValue(name, out var image) && image.TryGetValue("netsync", out var flag))
                enabled = serialization.Read<bool>(flag);
            else if (!defaults.TryGetValue(name, out enabled))
            {
                if (constructorDefaults != null)
                {
                    if (!constructorDefaults.TryGetValue(name, out var constructor) || !constructor.TryGetValue("netsync", out var constructorFlag)) return false;
                    enabled = serialization.Read<bool>(constructorFlag);
                }
                else
                    // Legacy callers still capture immediately; native room preparation supplies
                    // frozen constructor images and never constructs a fresh fallback here.
                    enabled = factory.GetComponent(registration).NetSyncEnabled;
            }
            result.Add(new(name, enabled)
                { PrototypeNetSyncEnabled = defaults.TryGetValue(name, out var original) ? original : null });
        }
        contract = Array.AsReadOnly(result.ToArray());
        return true;
    }

    /// <summary>Conservative translation-invariant prefilter; preparation still reconciles exact inputs.</summary>
    internal static string? UnsupportedChange(KsProcgenMapComponentNetwork flag, IComponentFactory factory)
    {
        if (flag.ComponentType is "MetaData" or "Transform" &&
            flag.NetSyncEnabled != (flag.PrototypeNetSyncEnabled ?? true))
            return "UnsupportedRoomInstantiationCoreNetworkOverride";
        return flag.NetSyncEnabled && flag.PrototypeNetSyncEnabled == false &&
            factory.GetRegistration(flag.ComponentType).Networked
            ? "UnsupportedRoomInstantiationNetworkEnableOverride" : null;
    }
}
