using System.Diagnostics.CodeAnalysis;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Shared._KS14.Prototypes;

/// <summary>
///     Reads what an entity prototype declares from its resolved YAML, for components that only the other side has.
/// </summary>
public static class KsRawComponentExtensions
{
    /// <summary>
    ///     Finds the raw mapping of one component of an entity prototype, inherited ones included.
    /// </summary>
    public static bool KsTryGetRawComponent(
        this IPrototypeManager prototypeManager,
        string prototypeId,
        string componentName,
        [NotNullWhen(true)] out MappingDataNode? componentMapping)
    {
        componentMapping = null;
        if (!prototypeManager.TryGetMapping<EntityPrototype>(prototypeId, out var mapping)
            || !mapping.TryGet<SequenceDataNode>("components", out var components))
        {
            return false;
        }

        foreach (var node in components.Sequence)
        {
            if (node is MappingDataNode candidate
                && candidate.TryGet<ValueDataNode>("type", out var typeNode)
                && typeNode.Value == componentName)
            {
                componentMapping = candidate;
                return true;
            }
        }

        return false;
    }
}
