using System.Linq;
using System.Text;
using System.Threading;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPrototypeManifestSystem
{
    private MappingDataNode ApplyAuthoredOverlays(KsProcgenAuthoredPrototypeDeclaration declaration,
        MappingDataNode root, CaptureWork work, CancellationToken cancellationToken)
    {
        foreach (var source in KsProcgenAuthoredPrototypeLayer.Select(declaration.Overlays, declaration.Layers))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var layer = MaterializeAuthoredDocument(source.Source, work, cancellationToken, declarationIndex: source.DeclarationIndex);
            if (layer.Tag != null) throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeOverlay");
            Charge(layer);
            if (layer.Has("type") && (!layer.TryGet<ValueDataNode>("type", out var originalKind) || originalKind.Value != declaration.Kind))
                throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeOverlayKind");
            layer = ProjectAuthoredOverlayVariant(layer, source.Source, declaration.PrototypeId, work, cancellationToken,
                declarationIndex: source.DeclarationIndex);
            if (!layer.TryGet<ValueDataNode>("id", out var id) || id.IsNull || id.Tag != null || layer.GetKeyNode("id").Tag != null)
                throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeOverlay");
            if (layer.Has("type") && (!layer.TryGet<ValueDataNode>("type", out var kind) || kind.Value != declaration.Kind ||
                kind.Tag != null && !Tag(kind.Tag, "!PartialOnly") || layer.GetKeyNode("type").Tag != null))
                throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeOverlayKind");
            Charge(layer);
            var payload = KsProcgenTaggedMapping.Create(layer.Children.Where(pair => pair.Key is not ("id" or "type"))
                .Select(pair => (pair.Key, layer.GetKeyNode(pair.Key).Tag, pair.Value)).ToArray(), null, false);
            root = MergeMap(root, payload, 0, declaration.Kind == "entity");
            Charge(root);
        }
        return root;

        MappingDataNode MergeMap(MappingDataNode before, MappingDataNode patch, int depth, bool entityRoot)
        {
            Spend(depth);
            var entries = before.Children.ToDictionary(pair => pair.Key,
                pair => (Tag: before.GetKeyNode(pair.Key).Tag, Value: pair.Value), StringComparer.Ordinal);
            foreach (var (key, data) in patch.Children)
            {
                Spend(depth + 1);
                var keyTag = patch.GetKeyNode(key).Tag;
                CheckControl(keyTag); CheckControl(data.Tag);
                var clear = Tag(keyTag, "!Clear") || Tag(data.Tag, "!Clear");
                var remove = Tag(keyTag, "!Remove") || Tag(data.Tag, "!Remove");
                entries.TryGetValue(key, out var existing);
                if (clear && existing.Value != null)
                {
                    if (existing.Value is MappingDataNode) existing.Value = new MappingDataNode();
                    else if (existing.Value is SequenceDataNode) existing.Value = new SequenceDataNode();
                    entries[key] = existing;
                }
                if (remove)
                {
                    if (data.IsEmpty || existing.Value != null && Equal(existing.Value, data, depth + 1)) entries.Remove(key);
                    continue;
                }
                var value = StripControl(data);
                if (existing.Value is MappingDataNode map && value is MappingDataNode newMap)
                    value = MergeMap(map, newMap, depth + 1, entityRoot: false);
                else if (existing.Value is SequenceDataNode sequence && value is SequenceDataNode newSequence)
                    value = MergeSequence(sequence, newSequence, depth + 1, entityRoot && key == "components");
                else if (value.IsEmpty) continue; // Native partial replacement ignores empty values.
                entries[key] = (Tag(keyTag, "!Clear") ? existing.Tag : keyTag ?? existing.Tag, value);
            }
            return KsProcgenTaggedMapping.Create(entries.Select(pair => (pair.Key, pair.Value.Tag, pair.Value.Value)).ToArray(), before.Tag, before.IsNull);
        }

        SequenceDataNode MergeSequence(SequenceDataNode before, SequenceDataNode patch, int depth, bool components)
        {
            Spend(depth);
            var values = before.ToList();
            // Native partial sequences process the incoming entries from last to first.
            for (var index = patch.Count - 1; index >= 0; index--)
            {
                Spend(depth + 1);
                var data = patch[index];
                if (KsProcgenAuthoredOverlayIndex.CombineCommand(data) is { } command)
                {
                    var target = KsProcgenAuthoredOverlayIndex.Parse(command, "!CombineIndex:", values.Count);
                    if (target < values.Count)
                    {
                        var payload = KsProcgenAuthoredOverlayIndex.Payload(data, command);
                        if (values[target] is MappingDataNode map && payload is MappingDataNode mapPatch)
                        {
                            var merged = MergeMap(map, mapPatch, depth + 1, entityRoot: false);
                            if (merged.IsEmpty) values.RemoveAt(target);
                            else if (components && !merged.Has("type"))
                                throw new KsProcgenCapturedPrototypeException("UnsupportedAuthoredOverlayIdentityRemoval");
                            else values[target] = merged;
                        }
                        else if (values[target] is SequenceDataNode sequence && payload is SequenceDataNode sequencePatch)
                            values[target] = MergeSequence(sequence, sequencePatch, depth + 1, components: false);
                    }
                    continue;
                }
                if (KsProcgenAuthoredOverlayIndex.Prefix(data.Tag, "!Index:"))
                {
                    var target = KsProcgenAuthoredOverlayIndex.Parse(data.Tag!, "!Index:", values.Count);
                    values.Insert(target, KsProcgenAuthoredOverlayIndex.Payload(data, data.Tag!));
                    if (values.Count > work.Limits.MaximumNodes) throw new KsProcgenCapturedPrototypeException("AuthoredOverlaySequenceBudget");
                    continue;
                }
                CheckControl(data.Tag);
                if (Tag(data.Tag, "!Remove"))
                {
                    var found = -1;
                    for (var candidate = 0; candidate < values.Count; candidate++)
                        if (Equal(values[candidate], data, depth + 1)) { found = candidate; break; }
                    if (found >= 0) values.RemoveAt(found);
                    continue;
                }
                if (components)
                {
                    if (data is not MappingDataNode item || !item.TryGet<ValueDataNode>("type", out var type))
                        throw new KsProcgenCapturedPrototypeException("InvalidAuthoredOverlayComponent");
                    var found = -1;
                    for (var candidate = 0; candidate < values.Count; candidate++)
                    {
                        Spend(depth + 1);
                        if (values[candidate] is MappingDataNode mapping && mapping.TryGet<ValueDataNode>("type", out var candidateType) &&
                            candidateType.Value == type.Value) { found = candidate; break; }
                    }
                    if (found >= 0)
                    {
                        var merged = MergeMap((MappingDataNode) values[found], item, depth + 1, entityRoot: false);
                        if (merged.IsEmpty) values.RemoveAt(found);
                        else if (!merged.Has("type")) throw new KsProcgenCapturedPrototypeException("UnsupportedAuthoredOverlayIdentityRemoval");
                        else values[found] = merged;
                        continue;
                    }
                    if (item.Count == 1 && Tag(item.GetKeyNode(item.Keys.First()).Tag, "!Remove")) continue;
                }
                values.Add(StripControl(data));
                if (values.Count > work.Limits.MaximumNodes) throw new KsProcgenCapturedPrototypeException("AuthoredOverlaySequenceBudget");
            }
            return new SequenceDataNode(values) { Tag = before.Tag, IsNull = before.IsNull };
        }

        // Match the public native DataNode equality contracts, while metering recursive work.
        bool Equal(DataNode first, DataNode second, int depth)
        {
            Spend(depth);
            if (first is ValueDataNode scalar && second is ValueDataNode otherScalar) return scalar.Value == otherScalar.Value;
            if (first is SequenceDataNode sequence && second is SequenceDataNode otherSequence)
            {
                if (sequence.Count != otherSequence.Count) return false;
                for (var index = 0; index < sequence.Count; index++)
                    if (!Equal(sequence[index], otherSequence[index], depth + 1)) return false;
                return true;
            }
            if (first is MappingDataNode mapping && second is MappingDataNode otherMapping)
            {
                if (mapping.Count != otherMapping.Count || mapping.Tag != otherMapping.Tag) return false;
                foreach (var (key, value) in mapping.Children)
                {
                    Spend(depth + 1);
                    if (!otherMapping.TryGet(key, out var otherValue) || !Equal(value, otherValue, depth + 1)) return false;
                }
                return true;
            }
            return false;
        }

        DataNode StripControl(DataNode value)
        {
            if (!Tag(value.Tag, "!Clear") && !Tag(value.Tag, "!Remove")) return value;
            DataNode result = value switch
            {
                ValueDataNode scalar => new ValueDataNode(scalar.Value) { IsNull = scalar.IsNull },
                MappingDataNode mapping => KsProcgenTaggedMapping.Create(mapping.Children.Select(pair =>
                    (pair.Key, mapping.GetKeyNode(pair.Key).Tag, pair.Value)).ToArray(), null, mapping.IsNull),
                SequenceDataNode sequence => new SequenceDataNode(sequence) { IsNull = sequence.IsNull },
                _ => throw new KsProcgenCapturedPrototypeException("UnsupportedAuthoredOverlayShape"),
            };
            return result;
        }
        void Spend(int depth)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (depth > work.MaximumDepth || !work.SpendValidation())
                throw new KsProcgenCapturedPrototypeException("AuthoredOverlayWorkBudget");
        }
        void Charge(DataNode value)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!work.Write(value, new StringBuilder(), 0)) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
        }
    }

    private static bool Tag(string? value, string expected) => string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
    private static void CheckControl(string? tag)
    {
        if (tag == null || Tag(tag, "!Clear") || Tag(tag, "!Remove")) return;
        if (Tag(tag, "!PartialOnly") || Tag(tag, "!PartialModified") || tag.StartsWith("!Index:", StringComparison.OrdinalIgnoreCase) ||
            tag.StartsWith("!CombineIndex:", StringComparison.OrdinalIgnoreCase))
            throw new KsProcgenCapturedPrototypeException("UnsupportedAuthoredPartialDirective");
    }
}
