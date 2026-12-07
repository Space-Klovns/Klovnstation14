using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomInstantiationSystem
{
    /// <summary>Reject hook drift before the first initialization callback; map caches are not initialized yet.</summary>
    private bool VerifyBeforeStartup(KsProcgenExtractedMapEntity source, int gridYamlUid, EntityUid memberUid,
        EntityUid expectedParentUid, Vector2i origin, int quarterTurns, KsProcgenReferenceReadbackWork work,
        out KsProcgenIssue? issue)
    {
        issue = null;
        if (!work.Spend()) return ComponentBudget(out issue);
        if (!TryComp(memberUid, out TransformComponent? transformComponent) ||
            !TryComp(memberUid, out MetaDataComponent? metadataComponent) ||
            EntityManager.IsQueuedForDeletion(memberUid) || Terminating(memberUid) ||
            metadataComponent.EntityLifeStage != EntityLifeStage.PreInit || !metadataComponent.EntityPaused ||
            (metadataComponent.EntityPrototype?.ID ?? string.Empty) != source.PrototypeId ||
            transformComponent.ParentUid != expectedParentUid || transformComponent.Anchored != source.Anchored ||
            transformComponent.NoLocalRotation != source.NoLocalRotation)
            return Reject("RoomInstantiationPreStartupDrift", "Loading or pause callbacks changed a member's identity, parent, flags or uninitialized lifecycle.", out issue);
        if (!TryPose(source, gridYamlUid, origin, quarterTurns, out var position, out var rotation, out issue)) return false;
        var preservePose = source.ParentYamlUid == gridYamlUid ||
            (metadataComponent.Flags & MetaDataFlags.InContainer) == MetaDataFlags.None;
        if (!MatchesPose(transformComponent, position, rotation, preservePose))
            return Reject("RoomInstantiationPreStartupDrift", "Loading or pause callbacks changed an authored member pose before initialization.", out issue);
        // Do not require MapUid/MapID caches here: native raw transform loading establishes
        // those during initialization. The independently validated complete parent tree is authoritative.
        return true;
    }

    /// <summary>Read native membership only; do not serialize live components or invoke authored getters.</summary>
    private bool VerifyComponents(KsProcgenExtractedMapEntity source, EntityUid memberUid,
        KsProcgenReferenceReadbackWork work, out KsProcgenIssue? issue)
    {
        issue = null;
        if (!source.HasComponentContract)
            return Reject("RoomInstantiationComponentContractRequired", "Copied members require captured component membership.", out issue);
        if (!source.HasNetworkContract)
            return Reject("RoomInstantiationNetworkContractRequired", "Copied members require final captured network declarations.", out issue);
        if (!source.HasReferenceShapeContract)
            return Reject("RoomInstantiationReferenceShapeContractRequired", "Copied members require captured reference-bearing shapes.", out issue);
        if (!source.HasEffectiveReferenceContract)
            return Reject("RoomInstantiationEffectiveReferenceContractRequired", "Copied members require captured effective reference images.", out issue);
        if (!source.HasConstructorDefaultContract)
            return Reject("RoomInstantiationConstructorContractRequired", "Copied members require captured constructor defaults.", out issue);
        var networkIssue = KsProcgenNativeNetworkAudit.Capture(EntityManager, memberUid, work, out var network);
        if (networkIssue != null)
            return networkIssue == "ComponentMembershipBudget" ? ComponentBudget(out issue) :
                Reject("RoomInstantiation" + networkIssue, "The copied member's native network map changed.", out issue);
        if (!work.Spend()) return ComponentBudget(out issue);
        var hasSpriteImage = TryComp(memberUid, out KsProcgenSpriteOverrideComponent? spriteOverride);
        if (hasSpriteImage != (source.ClientSpriteImage != null) ||
            hasSpriteImage && (spriteOverride!.Image != source.ClientSpriteImage ||
                network!.Inspect(Factory.GetRegistration(typeof(KsProcgenSpriteOverrideComponent)), spriteOverride, declaredEnabled: true) != null))
            return Reject("RoomInstantiationClientSpriteDrift", "The copied member's client Sprite declaration changed.", out issue);
        var networkIndex = 0;
        foreach (var name in source.RequiredComponentTypes)
        {
            if (!work.Spend()) return ComponentBudget(out issue);
            if (!Factory.TryGetRegistration(name, out var registration))
            {
                if (Factory.IsIgnored(name)) continue;
                return Reject("RoomInstantiationComponentRegistrationDrift", "A captured component registration disappeared.", out issue);
            }
            if (!EntityManager.TryGetComponent(memberUid, registration.Idx, out var component) || component.Deleted)
                return Reject("RoomInstantiationComponentMissing", "Loading or startup removed a required captured component: " + name, out issue);
            if (networkIndex >= source.ComponentNetwork.Count || source.ComponentNetwork[networkIndex].ComponentType != name)
                return Reject("RoomInstantiationNetworkContractDrift", "Final network declarations must match the registered required components.", out issue);
            networkIssue = network!.Inspect(registration, component, source.ComponentNetwork[networkIndex++].NetSyncEnabled);
            if (networkIssue != null)
                return Reject("RoomInstantiation" + networkIssue, "Loading or startup changed captured networking for: " + name, out issue);
        }
        if (networkIndex != source.ComponentNetwork.Count)
            return Reject("RoomInstantiationNetworkContractDrift", "Final network declarations contain unexpected components.", out issue);
        foreach (var name in source.RemovedComponentTypes)
        {
            if (!work.Spend()) return ComponentBudget(out issue);
            if (!Factory.TryGetRegistration(name, out var registration))
            {
                if (Factory.IsIgnored(name)) continue;
                return Reject("RoomInstantiationComponentRegistrationDrift", "A removed component registration disappeared.", out issue);
            }
            if (EntityManager.TryGetComponent(memberUid, registration.Idx, out var component) && !component.Deleted)
                return Reject("RoomInstantiationRemovedComponentRestored", "Loading or startup restored an explicitly removed component: " + name, out issue);
        }
        return true;
    }

    private static bool ComponentBudget(out KsProcgenIssue? issue) =>
        Reject("RoomInstantiationReferenceBudget", "Component membership exhausted the shared native audit allowance.", out issue);
}
