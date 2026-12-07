using Robust.Shared.Serialization.Markdown;
using System.Globalization;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomMapCaptureSystem
{
    private sealed partial class SourceReferenceContext
    {
        /// <summary>
        /// Follow the returned validation graph, not scalar identity: dictionary validators may
        /// construct new key nodes. A custom validator that hides an observed slot stays opaque.
        /// </summary>
        public bool TryLocate(ValidationNode validation, List<KsProcgenMapReferenceLocation> output)
        {
            if (_observations.Count == 0) return true;
            var located = new HashSet<ValidationNode>(ReferenceEqualityComparer.Instance);
            var locatedNulls = new Dictionary<DataNode, HashSet<KsProcgenMapReferenceKind>>(ReferenceEqualityComparer.Instance);
            var pending = new Stack<(ValidationNode Node, string Path, int Depth)>();
            var result = new List<KsProcgenMapReferenceLocation>();
            var snapshot = validation as KsProcgenValidationSnapshot;
            var tree = snapshot?.Tree ?? validation;
            pending.Push((tree, string.Empty, 0));
            while (pending.TryPop(out var current))
            {
                if (!Spend()) return false;
                if (current.Depth > _work.Limits.MaximumOverrideDepth)
                {
                    Issue = new("RoomEntityOverrideDepthBudget", "Typed reference paths exceed the captured override depth allowance.");
                    return false;
                }
                var original = snapshot?.OriginalLeaf(current.Node) ?? current.Node;
                if (_observations.TryGetValue(original, out var observation))
                {
                    if (current.Path.Length > _work.Limits.MaximumReferencePathCharacters - _work.ReferencePathCharacters)
                    {
                        Issue = new("RoomEntityReferencePathBudget", "Typed reference paths exhausted their cumulative character allowance.");
                        return false;
                    }
                    _work.ReferencePathCharacters += current.Path.Length;
                    located.Add(original);
                    result.Add(new(_component, observation.Kind, observation.Target, current.Path, IsNull: observation.IsNull));
                    if (observation.IsNull && current.Node is ValidatedValueNode nullable)
                    {
                        var originalData = snapshot?.OriginalData(nullable.DataNode) ?? nullable.DataNode;
                        if (!locatedNulls.TryGetValue(originalData, out var kinds)) locatedNulls.Add(originalData, kinds = new());
                        kinds.Add(observation.Kind);
                    }
                }
                switch (current.Node)
                {
                    case ValidatedMappingNode mapping:
                        foreach (var (key, value) in mapping.Mapping)
                        {
                            if (key is not ValidatedValueNode { DataNode: ValueDataNode scalar }) return false;
                            var escaped = scalar.Value.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
                            pending.Push((key, current.Path + "/k:" + escaped, current.Depth + 1));
                            pending.Push((value, current.Path + "/v:" + escaped, current.Depth + 1));
                        }
                        break;
                    case ValidatedSequenceNode sequence:
                        for (var index = 0; index < sequence.Sequence.Count; index++)
                            pending.Push((sequence.Sequence[index], current.Path + "/s:" + index.ToString(CultureInfo.InvariantCulture), current.Depth + 1));
                        break;
                }
            }
            if (located.Count != _observations.Count)
            foreach (var (node, observation) in _observations)
            {
                if (located.Contains(node)) continue;
                if (!Spend()) return false;
                // DataDefinition replaces an intermediate null validation with its final field node.
                // Only that exact scalar/kind pair may account for an intermediate observation.
                if (!observation.IsNull || node is not ValidatedValueNode nullable ||
                    !locatedNulls.TryGetValue(nullable.DataNode, out var kinds) || !kinds.Contains(observation.Kind)) return false;
            }
            output.AddRange(result);
            return true;
        }
    }
}
