using System.Diagnostics.CodeAnalysis;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown;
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
    /// <remarks>
    ///     The engine leaves a component this side doesn't have out of inheritance, so its fields are gathered from the
    ///     parents here. Walks them on every call: keep the answer.
    /// </remarks>
    public static bool KsTryGetRawComponent(
        this IPrototypeManager prototypeManager,
        string prototypeId,
        string componentName,
        [NotNullWhen(true)] out MappingDataNode? componentMapping)
    {
        componentMapping = null;
        if (!prototypeManager.TryGetMapping<EntityPrototype>(prototypeId, out var mapping))
            return false;

        if (mapping.TryGet<SequenceDataNode>("components", out var components))
            componentMapping = FindComponent(components, componentName);

        if (!mapping.TryGet("parent", out var parentNode))
            return componentMapping != null;

        // The nearest prototype to set a field wins, and an earlier parent over a later one.
        foreach (var parentId in ReadIds(parentNode))
        {
            if (!prototypeManager.KsTryGetRawComponent(parentId, componentName, out var parentMapping))
                continue;

            if (componentMapping == null)
            {
                componentMapping = parentMapping;
                continue;
            }

            // The prototype manager's own nodes must not be changed.
            MappingDataNode? merged = null;
            foreach (var (key, value) in parentMapping)
            {
                if (componentMapping.Has(key))
                    continue;

                merged ??= componentMapping.ShallowClone();
                merged.Add(key, value);
            }

            componentMapping = merged ?? componentMapping;
        }

        return componentMapping != null;
    }

    private static MappingDataNode? FindComponent(SequenceDataNode components, string componentName)
    {
        foreach (var node in components.Sequence)
        {
            if (node is MappingDataNode candidate
                && candidate.TryGet<ValueDataNode>("type", out var typeNode)
                && typeNode.Value == componentName)
            {
                return candidate;
            }
        }

        return null;
    }

    private static IEnumerable<string> ReadIds(DataNode node)
    {
        if (node is ValueDataNode single)
        {
            yield return single.Value;
        }
        else if (node is SequenceDataNode sequence)
        {
            foreach (var entry in sequence.Sequence)
            {
                if (entry is ValueDataNode value)
                    yield return value.Value;
            }
        }
    }
}
