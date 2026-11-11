namespace Content.Server._KS14.Procedural;

/// <summary>One member's public native network map; no mutation, component constructors or serialization.</summary>
internal sealed class KsProcgenNativeNetworkAudit
{
    private readonly Dictionary<ushort, IComponent> _byId = new();
    private readonly HashSet<IComponent> _components = new(ReferenceEqualityComparer.Instance);

    internal static string? Capture(IEntityManager entities, EntityUid member,
        KsProcgenReferenceReadbackWork work, out KsProcgenNativeNetworkAudit? audit)
    {
        audit = null;
        if (!entities.TryGetComponent<MetaDataComponent>(member, out var metadata) || metadata.Deleted)
            return "ComponentMetadataMissing";
        var captured = new KsProcgenNativeNetworkAudit();
        foreach (var (networkId, component) in entities.GetNetComponents(member, meta: metadata))
        {
            if (!work.Spend()) return "ComponentMembershipBudget";
            if (!captured._byId.TryAdd(networkId, component) || !captured._components.Add(component))
                return "ComponentNetworkMembershipDrift";
        }
        audit = captured;
        return null;
    }

    internal string? Inspect(ComponentRegistration registration, IComponent component, bool declaredEnabled)
    {
        var expectedEnabled = registration.Networked && declaredEnabled;
        if (component.NetSyncEnabled != expectedEnabled) return "ComponentNetworkFlagDrift";
        if (!registration.Networked)
            return _components.Contains(component) ? "ComponentNetworkMembershipDrift" : null;
        if (registration.NetID is not { } networkId) return "ComponentNetworkRegistrationDrift";
        var listed = _byId.TryGetValue(networkId, out var listedComponent);
        return listed != expectedEnabled || listed && !ReferenceEquals(listedComponent, component) ||
            !listed && _components.Contains(component) ? "ComponentNetworkMembershipDrift" : null;
    }
}
