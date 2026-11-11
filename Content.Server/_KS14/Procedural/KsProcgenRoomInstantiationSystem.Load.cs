using Robust.Shared.Serialization;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomInstantiationSystem
{
    /// <summary>Load frozen component images after every room alias has been allocated.</summary>
    private void LoadCapturedMember(EntityUid memberUid, PreparedMember member, KsProcgenRoomGraphContext context)
    {
        // Allocation uses captured prototype defaults through the public override registry.
        // These final room images add authored values and graph aliases before initialization;
        // native prototype metadata remains engine-owned and is audited separately.
        foreach (var name in member.Removed)
        {
            if (name is "MetaData" or "Transform")
                throw new InvalidOperationException("Captured members cannot remove their essential components.");
            if (Factory.TryGetRegistration(name, out var removed)) RemComp(memberUid, removed.Type);
        }
        foreach (var (name, data) in member.Components)
        {
            if (member.Removed.Contains(name)) continue;
            if (!Factory.TryGetRegistration(name, out var registration))
            {
                if (Factory.IsIgnored(name)) continue;
                throw new InvalidOperationException("Captured component registration disappeared: " + name);
            }
            var decoded = (IComponent) _serialization.Read(registration.Type, data, context: context,
                notNullableOverride: true)!;
            if (EntityManager.TryGetComponent(memberUid, registration.Idx, out var existing))
            {
                _serialization.CopyTo(decoded, ref existing, context: context, notNullableOverride: true);
                continue;
            }
            if (decoded is ISerializationHooks)
            {
                // Native map loading establishes Owner before copying hook-bearing components.
                existing = Factory.GetComponent(registration);
                // The public AddComponent path registers the network map before CopyTo. Set the
                // captured flag on this detached instance so hooks never leave stale membership.
                existing.NetSyncEnabled = decoded.NetSyncEnabled;
                AddComp(memberUid, existing);
                _serialization.CopyTo(decoded, ref existing, context: context, notNullableOverride: true);
                continue;
            }
            _dependencies.InjectDependencies(decoded);
            AddComp(memberUid, decoded);
        }
    }
}
