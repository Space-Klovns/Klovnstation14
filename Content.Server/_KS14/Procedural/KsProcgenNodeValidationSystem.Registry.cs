using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenNodeValidationSystem
{
    internal sealed class UninspectedRegistryComponentNode(DataNode node, string componentName, bool ignored)
        : ErrorNode(node, "Server component schema is unavailable for scoped reference inspection.", alwaysRelevant: false)
    {
        public string ComponentName { get; } = componentName;
        public bool Ignored { get; } = ignored;
    }

    private sealed partial class Visitor
    {
        /// <summary>Keep component-registry children inside the scoped traversal, not native fallback.</summary>
        private ValidationNode Registry(DataNode node, int depth)
        {
            if (node is not SequenceDataNode sequence)
                return new ErrorNode(node, "Component registry declaration requires a sequence.");
            var entries = new List<ValidationNode>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            var types = new HashSet<Type>();
            foreach (var entry in sequence)
            {
                if (!spend()) return new ErrorNode(node, "Scoped component registry allowance exhausted.");
                if (entry is not MappingDataNode mapping || !mapping.TryGet<ValueDataNode>("type", out var name) ||
                    name.IsNull || string.IsNullOrWhiteSpace(name.Value) || name.Value.Length > 256)
                {
                    entries.Add(new ErrorNode(entry, "Component registry entries require a bounded type name."));
                    continue;
                }
                if (!names.Add(name.Value))
                { entries.Add(new ErrorNode(entry, "Duplicate component in registry declaration.")); continue; }
                if (!owner.Factory.TryGetRegistration(name.Value, out var registration))
                {
                    entries.Add(new UninspectedRegistryComponentNode(entry, name.Value, owner.Factory.IsIgnored(name.Value)));
                    continue;
                }
                if (!types.Add(registration.Type))
                { entries.Add(new ErrorNode(entry, "Duplicate component registration in registry declaration.")); continue; }
                var fields = KsProcgenTaggedMapping.WithoutType(mapping);
                entries.Add(Validate(registration.Type, fields, depth + 1));
            }
            return new ValidatedSequenceNode(entries);
        }
    }
}
