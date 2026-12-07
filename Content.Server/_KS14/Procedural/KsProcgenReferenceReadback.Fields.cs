namespace Content.Server._KS14.Procedural;

internal sealed partial class KsProcgenReferenceReadback
{
    private bool TryField(object owner, string tag, int depth, out object? value, out Type? valueType)
    {
        value = null; valueType = null;
        if (!work.Spend() || depth > 128 ||
            !KsProcgenNativeFieldSchema.TryGetSchema(owner.GetType(), 4096, out var fields)) return false;
        var matches = 0;
        foreach (var field in fields)
        {
            if (!work.Spend()) return false;
            if (field.Include || field.Tag != tag) continue;
            if (field.CustomSerializer != null &&
                !KsProcgenNativeCollectionStorage.IsDefaultCollectionCodec(field.FieldType, field.CustomSerializer) &&
                !KsProcgenBlackboardSchema.Matches(field.FieldType, field.CustomSerializer) &&
                !KsProcgenConstructionNodeCodec.Matches(field.FieldType, field.CustomSerializer) &&
                !KsProcgenFixtureCodec.Matches(field.FieldType, field.CustomSerializer)) return false;
            if (KsProcgenNativeReferenceAccess.TryRead(owner, field, out var nativeValue))
                value = nativeValue;
            else
            {
                if (!KsProcgenNativeFieldSchema.TryStorage(owner.GetType(), field, () => work.Spend(), out var storage)) return false;
                value = storage!.GetValue(owner);
            }
            valueType = field.FieldType; matches++;
        }
        if (matches != 0) return matches == 1;
        foreach (var field in fields)
        {
            if (!work.Spend()) return false;
            if (!field.Include) continue;
            if (field.CustomSerializer != null || !KsProcgenNativeFieldSchema.TryStorage(owner.GetType(), field,
                    () => work.Spend(), out var storage)) return false;
            var included = storage!.GetValue(owner);
            if (included == null || !TryField(included, tag, depth + 1, out var nested, out var nestedType)) continue;
            matches++; value = nested; valueType = nestedType;
        }
        return !work.Exhausted && matches == 1;
    }
}
