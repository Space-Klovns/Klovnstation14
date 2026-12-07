using Robust.Shared.Serialization.Markdown.Mapping;

namespace Content.Server._KS14.Procedural;

internal sealed partial class KsProcgenCapturedDataWriter
{
    /// <summary>Flattened configurations must have one owner for each serialized tag.</summary>
    private void CheckIncludedOwnership(object value, IReadOnlyList<KsProcgenDataFieldSchema> fields, int depth)
    {
        var hasIncludes = false;
        foreach (var field in fields) hasIncludes |= field.Include;
        if (!hasIncludes) return;
        var owners = new HashSet<string>(StringComparer.Ordinal);
        CollectIncludedTags(value, fields, owners, depth);
    }

    private void CollectIncludedTags(object value, IReadOnlyList<KsProcgenDataFieldSchema> fields,
        HashSet<string> owners, int depth)
    {
        Spend(depth);
        foreach (var field in fields)
        {
            Spend(depth + 1);
            if (!field.Include)
            {
                if (!owners.Add(field.Tag))
                    throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedIncludedConflict");
                continue;
            }
            var member = FindMember(value.GetType(), field);
            if (member == null) throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedFieldDeclaration");
            var included = ReadMember(value, member, field);
            if (included == null) continue;
            if (IsDictionaryCodec(field))
            {
                if (WriteField(field, included, depth + 1) is not MappingDataNode dictionary)
                    throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedIncludedCodec",
                        detail: value.GetType().FullName + "." + field.MemberName);
                foreach (var key in dictionary.Children.Keys)
                {
                    Spend(depth + 1);
                    if (!owners.Add(key)) throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedIncludedConflict");
                }
                continue;
            }
            if (field.CustomSerializer != null)
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedIncludedCodec",
                    detail: value.GetType().FullName + "." + field.MemberName);
            if (!KsProcgenNativeFieldSchema.TryGetSchema(included.GetType(), 4096, out var childFields))
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedIncludedCodec");
            CollectIncludedTags(included, childFields, owners, depth + 1);
        }
    }

    private void CompleteIncluded(KsProcgenDataFieldSchema field, object? value, MappingDataNode parent, int depth)
    {
        if (value == null) return;
        if (field.CustomSerializer != null && !IsDictionaryCodec(field) || WriteField(field, value, depth + 1) is not MappingDataNode child)
            throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedIncludedCodec");
        // Complete against the child's own mapping. Visiting the parent here would let a
        // nested input-only field overwrite unrelated direct or sibling-included fields.
        Complete(field.FieldType, value, child, depth + 1);
        foreach (var (key, node) in child.Children)
        {
            Spend(depth + 1);
            if (child.GetKeyNode(key).Tag != null)
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedIncludedKeyTagCodec");
            parent[key] = node;
        }
    }
}
