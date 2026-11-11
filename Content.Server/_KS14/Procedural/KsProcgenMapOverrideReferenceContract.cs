using System.Linq;

namespace Content.Server._KS14.Procedural;

/// <summary>Raw authored override slots, distinct from the final default/override load-image contract.</summary>
public sealed class KsProcgenMapOverrideReferenceContract
{
    internal KsProcgenMapOverrideReferenceContract(IEnumerable<KsProcgenMapReferenceLocation> locations,
        IEnumerable<KsProcgenMapReferenceSet> sets, IEnumerable<KsProcgenMapReferenceShape> shapes)
    {
        Locations = Array.AsReadOnly(locations.OrderBy(location => location.ComponentType, StringComparer.Ordinal)
            .ThenBy(location => location.Path, StringComparer.Ordinal).ThenBy(location => location.Kind)
            .ThenBy(location => location.TargetYamlUid).ToArray());
        Sets = Array.AsReadOnly(sets.OrderBy(set => set.ComponentType, StringComparer.Ordinal)
            .ThenBy(set => set.Path, StringComparer.Ordinal).ToArray());
        Shapes = Array.AsReadOnly(shapes.OrderBy(shape => shape.ComponentType, StringComparer.Ordinal)
            .ThenBy(shape => shape.Path, StringComparer.Ordinal).ThenBy(shape => shape.Kind)
            .ThenBy(shape => shape.DeclaredType, StringComparer.Ordinal).ToArray());
    }

    public IReadOnlyList<KsProcgenMapReferenceLocation> Locations { get; }
    public IReadOnlyList<KsProcgenMapReferenceSet> Sets { get; }
    public IReadOnlyList<KsProcgenMapReferenceShape> Shapes { get; }
}
