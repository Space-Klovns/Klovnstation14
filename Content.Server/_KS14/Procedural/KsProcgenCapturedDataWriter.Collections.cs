using System.Collections;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

internal sealed partial class KsProcgenCapturedDataWriter
{
    private bool CompleteCollection(Type declaredType, object value, DataNode node, int depth)
    {
        var type = value.GetType();
        if (value is string || value is not IEnumerable enumerable) return false;
        // A definition may expose IEnumerable or a dictionary view as a convenience (Solution
        // is one example). Its native mapping follows declared fields, not that runtime view.
        if (KsProcgenNativeFieldSchema.TryGetSchema(type, 4096, out _))
        {
            if (node is MappingDataNode) return false;
            // A custom sequence codec for a definition does not establish correspondence between
            // its convenience enumerator and declared input-only fields. Require an explicit codec
            // adapter when those fields need completion instead of silently dropping them.
            if (NeedsCompletion(type, new()))
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedDefinitionCollectionCodec",
                    detail: type.FullName + " -> " + node.GetType().Name);
            return true;
        }
        var mapArguments = MapArguments(type);
        if (mapArguments != null && node is MappingDataNode mapping)
        {
            if (NeedsCompletion(mapArguments[0], new()))
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedDictionaryKeyCodec");
            if (!NeedsCompletion(mapArguments[1], new())) return true;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in enumerable)
            {
                Spend(depth + 1);
                object? keyValue;
                object? childValue;
                if (entry is DictionaryEntry pair) { keyValue = pair.Key; childValue = pair.Value; }
                else
                {
                    if (entry == null || entry.GetType() != typeof(KeyValuePair<,>).MakeGenericType(mapArguments))
                        throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedDictionaryShape");
                    // KeyValuePair exposes both values through public properties; no private
                    // collection storage is read, including for frozen/read-only dictionaries.
                    keyValue = entry.GetType().GetProperty("Key")!.GetValue(entry);
                    childValue = entry.GetType().GetProperty("Value")!.GetValue(entry);
                }
                var key = CaptureWriterOutput(serialization.WriteValue(mapArguments[0], keyValue, alwaysWrite: true, context: context), depth + 1);
                if (key is not ValueDataNode scalar || !seen.Add(scalar.Value) || !mapping.TryGet(scalar.Value, out var child))
                    throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedDictionaryShape");
                Complete(mapArguments[1], childValue, child, depth + 1);
            }
            if (seen.Count != mapping.Count) throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedDictionaryShape");
            return true;
        }
        if (node is not SequenceDataNode sequence)
        {
            if (NeedsCompletion(declaredType, new()))
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedCollectionShape",
                    detail: type.FullName + " as " + declaredType.FullName + " -> " + node.GetType().Name);
            return true;
        }
        var element = type.IsArray ? type.GetElementType() : declaredType.IsGenericType &&
            declaredType.GetGenericArguments().Length == 1 ? declaredType.GetGenericArguments()[0] :
            type.IsGenericType && type.GetGenericArguments().Length == 1 ? type.GetGenericArguments()[0] : null;
        if (element == null)
        {
            if (NeedsCompletion(declaredType, new()))
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedCollectionShape",
                    detail: type.FullName + " as " + declaredType.FullName + " -> " + node.GetType().Name);
            return true;
        }
        var index = 0;
        foreach (var child in enumerable)
        {
            Spend(depth + 1);
            if (index >= sequence.Count) throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedCollectionShape",
                    detail: type.FullName + " as " + declaredType.FullName + " -> " + node.GetType().Name);
            Complete(element, child, sequence[index++], depth + 1);
        }
        if (index != sequence.Count) throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedCollectionShape",
                    detail: type.FullName + " as " + declaredType.FullName + " -> " + node.GetType().Name);
        return true;
    }

    private static Type[]? MapArguments(Type type)
    {
        Type[]? result = null;
        foreach (var contract in type.GetInterfaces())
        {
            if (!contract.IsGenericType) continue;
            var definition = contract.GetGenericTypeDefinition();
            if (definition != typeof(IDictionary<,>) && definition != typeof(IReadOnlyDictionary<,>)) continue;
            var arguments = contract.GetGenericArguments();
            if (result != null && (result[0] != arguments[0] || result[1] != arguments[1]))
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedDictionaryShape");
            result = arguments;
        }
        return result;
    }
}
