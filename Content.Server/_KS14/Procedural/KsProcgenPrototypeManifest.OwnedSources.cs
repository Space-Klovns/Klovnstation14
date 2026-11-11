using System.Threading;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPrototypeManifest
{
    internal KsProcgenPrototypeManifest WithResolvedSources(IEnumerable<KsProcgenResolvedPrototypeSource> sources,
        int nodes, int characters, int validationNodes, long captureTraversalNodes,
        Action<int>? accountBytes = null, Action<int>? accountCharacters = null, CancellationToken cancellationToken = default) => new(Bodies, Limits, nodes, characters, ReferenceOccurrences,
        roots: Roots, entityReferenceSeeds: EntityReferenceSeeds, dependencyRoots: DependencyRoots,
        dependencies: Dependencies, abstractTemplates: AbstractTemplates, typedReferenceSeeds: TypedReferenceSeeds,
        resourceReferences: ResourceReferences, resources: Resources, resourceOccurrences: ResourceOccurrences,
        resourceReferenceSeeds: ResourceReferenceSeeds, nativeInputPreflightGaps: NativeInputPreflightGaps,
        resolvedSources: sources, validationNodes: validationNodes, captureTraversalNodes: captureTraversalNodes,
        variantMemberships: VariantMemberships, accountBytes: accountBytes, accountCharacters: accountCharacters,
        cancellationToken: cancellationToken);
}
