using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomInstantiationSystem
{
    /// <summary>Read native membership only; do not serialize live components or invoke authored getters.</summary>
    private bool VerifyComponents(KsProcgenExtractedMapEntity source, EntityUid memberUid,
        KsProcgenReferenceReadbackWork work, out KsProcgenIssue? issue)
    {
        issue = null;
        if (!source.HasComponentContract)
            return Reject("RoomInstantiationComponentContractRequired", "Copied members require captured component membership.", out issue);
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
        }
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
