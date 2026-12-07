using Content.Shared._KS14.Procedural;
using Robust.Shared.Serialization;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomInstantiationSystem
{
    /// <summary>Load frozen component images after every room alias has been allocated.</summary>
    private void LoadCapturedMember(EntityUid memberUid, PreparedMember member, KsProcgenRoomGraphContext context,
        Action checkpoint, KsProcgenReferenceReadbackWork work, List<KsProcgenValidationInput> loadInputs)
    {
        // Allocation uses captured prototype defaults through the public override registry.
        // These final room images add authored values and graph aliases before initialization;
        // native prototype metadata remains engine-owned and is audited separately.
        void CheckMember()
        {
            checkpoint();
            if (!TryComp(memberUid, out MetaDataComponent? metadata) || metadata.EntityLifeStage != EntityLifeStage.PreInit ||
                !HasComp<TransformComponent>(memberUid) || EntityManager.IsQueuedForDeletion(memberUid))
                throw new KsProcgenCapturedPrototypeException("RoomInstantiationMemberDrift",
                    detail: "A loading callback removed or advanced an uninitialized captured room member.");
        }
        CheckMember();
        foreach (var name in member.Removed)
        {
            CheckMember();
            if (name is "MetaData" or "Transform")
                throw new InvalidOperationException("Captured members cannot remove their essential components.");
            if (Factory.TryGetRegistration(name, out var removed)) RemComp(memberUid, removed.Type);
            CheckMember();
        }
        foreach (var (name, data) in member.Components)
        {
            CheckMember();
            if (member.Removed.Contains(name)) continue;
            if (!Factory.TryGetRegistration(name, out var registration))
            {
                if (Factory.IsIgnored(name)) continue;
                throw new InvalidOperationException("Captured component registration disappeared: " + name);
            }
            var input = CaptureLoadInput(data, work);
            loadInputs.Add(input);
            CheckMember();
            var decoded = (IComponent) _serialization.Read(registration.Type, input.Root, context: context,
                notNullableOverride: true)!;
            CheckMember();
            CheckLoadInput(input, work);
            if (EntityManager.TryGetComponent(memberUid, registration.Idx, out var existing))
            {
                _serialization.CopyTo(decoded, ref existing, context: context, notNullableOverride: true);
                CheckMember();
                CheckLoadInput(input, work);
                continue;
            }
            if (decoded is ISerializationHooks)
            {
                // Native map loading establishes Owner before copying hook-bearing components.
                existing = Factory.GetComponent(registration);
                CheckMember();
                CheckLoadInput(input, work);
                // The public AddComponent path registers the network map before CopyTo. Set the
                // captured flag on this detached instance so hooks never leave stale membership.
                existing.NetSyncEnabled = decoded.NetSyncEnabled;
                AddComp(memberUid, existing);
                CheckMember();
                CheckLoadInput(input, work);
                _serialization.CopyTo(decoded, ref existing, context: context, notNullableOverride: true);
                CheckMember();
                CheckLoadInput(input, work);
                continue;
            }
            _dependencies.InjectDependencies(decoded);
            CheckMember();
            CheckLoadInput(input, work);
            AddComp(memberUid, decoded);
            CheckMember();
            CheckLoadInput(input, work);
        }
        if (member.Source.ClientSpriteImage is { } image)
        {
            CheckMember();
            AddComp(memberUid, new KsProcgenSpriteOverrideComponent { Image = image });
            CheckMember();
        }
    }
}
