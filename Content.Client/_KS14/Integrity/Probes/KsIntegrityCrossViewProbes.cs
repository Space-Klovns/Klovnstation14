using Content.Shared._KS14.Integrity;
using Robust.Client.UserInterface;
using Robust.Shared.ContentPack;

namespace Content.Client._KS14.Integrity.Probes;

// B. Cross-view consistency.
//
// The reference launcher hides its mods from lists, but still needs the engine to find their systems, components
// and prototypes. So it exempts the engine's cache builder from filtering, and two engine APIs then read the same
// cache, one filtered and one not.

/// <summary>
///     B1. The engine's inheritance cache is unfiltered and its list of all types is filtered. A type in the
///         first and not the second is a hidden type.
/// </summary>
internal sealed class KsIntegrityEnumeratorDisagreementProbe : KsIntegrityProbe
{
    public override KsIntegrityProbeId Id => KsIntegrityProbeId.EnumeratorDisagreement;

    public override KsIntegrityCadence Cadence => KsIntegrityCadence.Frequent | KsIntegrityCadence.AssemblyAdded;

    public override IEnumerable<bool> RunSliced(KsIntegrityProbeContext context)
    {
        var allTypes = new HashSet<Type>(context.Surface.FindAllTypes());
        yield return true;

        foreach (var baseType in KsIntegrityBaseline.DiscoveredBaseTypes)
        {
            foreach (var child in context.Surface.GetAllChildren(baseType))
            {
                if (allTypes.Contains(child))
                    continue;

                context.Report(Id,
                    KsIntegrityFindingCode.TypeHiddenFromAllTypes,
                    KsIntegritySeverity.Definitive,
                    child.FullName);
            }

            yield return true;
        }
    }
}

/// <summary>
///     B2. Every type reachable from an engine registry must be defined by the assembly it reports. A cheat menu
///         is a control in the UI tree and a cheat's system is in the system list, whatever its assembly claims.
/// </summary>
internal sealed class KsIntegrityTypeMembershipProbe : KsIntegrityProbe
{
    /// <summary>
    ///     Types checked between two looks at the frame's budget.
    /// </summary>
    private const int TypesPerSlice = 256;

    private static readonly KsIntegrityRegistry[] Registries =
    {
        KsIntegrityRegistry.EntitySystems,
        KsIntegrityRegistry.Components,
        KsIntegrityRegistry.ConsoleCommands,
        KsIntegrityRegistry.Overlays,
        KsIntegrityRegistry.Dependencies,
    };

    public override KsIntegrityProbeId Id => KsIntegrityProbeId.TypeMembership;

    public override KsIntegrityCadence Cadence => KsIntegrityCadence.Frequent | KsIntegrityCadence.AssemblyAdded;

    public override IEnumerable<bool> RunSliced(KsIntegrityProbeContext context)
    {
        foreach (var registry in Registries)
        {
            // Copied first: a registry can change between two slices, and an enumerator must not outlive one.
            var types = new List<Type>(context.Surface.GetRegistryTypes(registry));
            foreach (var slice in CheckAll(context, types, RegistryPrefix(registry)))
                yield return slice;
        }

        foreach (var baseType in KsIntegrityBaseline.DiscoveredBaseTypes)
        {
            var children = new List<Type>(context.Surface.GetAllChildren(baseType));
            foreach (var slice in CheckAll(context, children, "child:"))
                yield return slice;
        }

        // The UI tree, as a work list. A control's children are copied in the slice that visits it, so the tree
        // changing between slices costs at most a control that has since been removed.
        var pending = new Stack<Control>(context.Surface.GetUiRoots());
        var visited = 0;
        while (pending.TryPop(out var control))
        {
            context.CheckType(Id, control.GetType(), "ui:");

            foreach (var child in control.Children)
                pending.Push(child);

            visited++;
            if (visited % TypesPerSlice == 0)
                yield return true;
        }
    }

    private IEnumerable<bool> CheckAll(KsIntegrityProbeContext context, List<Type> types, string prefix)
    {
        for (var i = 0; i < types.Count; i++)
        {
            context.CheckType(Id, types[i], prefix);

            if ((i + 1) % TypesPerSlice == 0)
                yield return true;
        }

        yield return true;
    }

    private static string RegistryPrefix(KsIntegrityRegistry registry)
    {
        switch (registry)
        {
            case KsIntegrityRegistry.EntitySystems:
                return "system:";
            case KsIntegrityRegistry.Components:
                return "component:";
            case KsIntegrityRegistry.ConsoleCommands:
                return "command:";
            case KsIntegrityRegistry.Overlays:
                return "overlay:";
            default:
                return "dependency:";
        }
    }
}

/// <summary>
///     B3. The reference launcher keeps its mods out of the mod loader's list on purpose, which leaves their
///         entry points the only ones no listed module backs.
/// </summary>
internal sealed class KsIntegrityUnlistedModuleProbe : KsIntegrityProbe
{
    public override KsIntegrityProbeId Id => KsIntegrityProbeId.UnlistedModule;

    public override KsIntegrityCadence Cadence => KsIntegrityCadence.Frequent | KsIntegrityCadence.AssemblyAdded;

    protected override void Run(KsIntegrityProbeContext context)
    {
        foreach (var entryPoint in context.Surface.GetAllChildren(typeof(GameShared)))
        {
            // The engine's own abstract bases (GameClient, GameServer) are not entry points of anything.
            if (entryPoint.IsAbstract)
                continue;

            var assembly = context.Surface.GetAssembly(entryPoint);
            if (context.TypeIndex.IsLoadedModule(assembly))
                continue;

            context.Report(Id,
                KsIntegrityFindingCode.EntryPointOutsideLoadedModules,
                KsIntegritySeverity.Definitive,
                KsIntegrityProbeContext.Describe(entryPoint, assembly));
        }
    }
}
