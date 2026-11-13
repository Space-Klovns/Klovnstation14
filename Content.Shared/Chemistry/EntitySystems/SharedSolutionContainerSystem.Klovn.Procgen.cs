using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Containers;
using Content.Shared.Fluids.Components;

namespace Content.Shared.Chemistry.EntitySystems;

public abstract partial class SharedSolutionContainerSystem
{
    /// <summary>Read a bounded paused local solution without redirects, access events or cache writes.</summary>
    public bool KsTryReadLocalFuelSolution(EntityUid ownerUid, string name, int maximumEntries,
        out Entity<SolutionComponent>? solution)
    {
        solution = null;
        if (string.IsNullOrEmpty(name) || name.Length > 128 || maximumEntries is < 0 or > 128 ||
            HasComp<SlotBasedConnectedContainerComponent>(ownerUid) || HasComp<SpillWhenWornComponent>(ownerUid) ||
            !MetaData(ownerUid).EntityPaused) return false;
        Entity<SolutionComponent> local;
        if (TryComp<SolutionComponent>(ownerUid, out var self) && self.Id == name) local = (ownerUid, self);
        else
        {
            if (!TryComp<SolutionManagerComponent>(ownerUid, out var manager) || manager.Solutions == null ||
                !manager.Solutions.TryGetValue(name, out local) ||
                !TryComp<SolutionComponent>(local.Owner, out var actual) || !ReferenceEquals(local.Comp, actual) || actual.Id != name ||
                !TryComp<ContainedSolutionComponent>(local.Owner, out var contained) || contained.Container != ownerUid ||
                Transform(local.Owner).ParentUid != ownerUid ||
                !ContainerSystem.TryGetContainingContainer(local.Owner, out var container) || container.Owner != ownerUid || container.ID != manager.Container)
                return false;
        }
        if (Terminating(local.Owner) || EntityManager.IsQueuedForDeletion(local.Owner) ||
            !MetaData(local.Owner).EntityPaused || local.Comp.Solution == null || local.Comp.Solution.Contents == null ||
            local.Comp.Solution.Contents.Count > maximumEntries) return false;
        solution = local;
        return true;
    }
}
