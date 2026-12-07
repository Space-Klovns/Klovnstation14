using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Validation;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenNodeValidationSystem
{
    private sealed partial class Visitor
    {
        private ValidationNode Fixtures(DataNode node, int depth)
        {
            if (node is not MappingDataNode mapping)
                return new ErrorNode(node, "Fixture declarations require an ID-to-fixture mapping.");
            var results = new List<ValidationNode>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (key, value) in mapping.Children)
            {
                if (!spend() || depth + 1 > maximumDepth)
                    return new ErrorNode(node, "Scoped fixture work/depth allowance exhausted.");
                if (!keys.Add(key))
                {
                    results.Add(new ErrorNode(mapping.GetKeyNode(key), $"Found duplicate fixture ID {key}"));
                    continue;
                }
                // Native FixtureSerializer forwards each value to the ordinary Fixture
                // definition and forces non-null loading. Keep that recursion scoped so
                // its shape and collision-flag fields share native observers and work.
                results.Add(Validate(typeof(Fixture), value, depth + 1, nullable: false));
            }
            return new ValidatedSequenceNode(results);
        }
    }
}
