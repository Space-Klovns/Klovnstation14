using Content.Server.NPC;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Reflection;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Generic;

namespace Content.Server._KS14.Procedural;

internal enum KsProcgenCollectionReadStatus : byte { Found, Missing, Unsupported, BudgetExceeded }

/// <summary>Public reads from known native containers, never arbitrary interface implementations or indexers.</summary>
internal static partial class KsProcgenNativeCollectionStorage
{
    private delegate KsProcgenCollectionReadStatus SequenceRead(object collection, int index,
        KsProcgenReferenceReadbackWork work, out object? value);
    private delegate KsProcgenCollectionReadStatus DictionaryRead(object collection, object key,
        KsProcgenReferenceReadbackWork work, out object? value);
    private static readonly MethodInfo SequenceMethod = typeof(KsProcgenNativeCollectionStorage)
        .GetMethod(nameof(ReadSequence), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo DictionaryMethod = typeof(KsProcgenNativeCollectionStorage)
        .GetMethod(nameof(ReadDictionary), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly ConcurrentDictionary<Type, SequenceRead> SequenceReaders = new();
    private static readonly ConcurrentDictionary<(Type Key, Type Value), DictionaryRead> DictionaryReaders = new();

    internal static bool SupportsKeyType(Type declaredType)
    {
        var type = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
        return type == typeof(string) || type.IsPrimitive || type.IsEnum || type == typeof(Enum) || type == typeof(EntProtoId) ||
            type == typeof(EntityUid) || type == typeof(NetEntity) || type == typeof(MapId) ||
            type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ProtoId<>);
    }

    /// <summary>Explicit public codecs with the same recursive format as their native default type writer.</summary>
    internal static bool IsDefaultCollectionCodec(Type type, Type? codec)
    {
        if (KsProcgenNativePairSchema.IsCodec(type, codec)) return true;
        if (!type.IsGenericType || codec?.IsGenericType != true) return false;
        var shape = type.GetGenericTypeDefinition();
        var format = codec.GetGenericTypeDefinition();
        var values = type.GetGenericArguments();
        var arguments = codec.GetGenericArguments();
        if (format == typeof(DictionarySerializer<,>))
            return TryDictionaryType(type, out var key, out var value) &&
                arguments[0] == key && arguments[1] == value;
        if (arguments.Length != 1 || values.Length != 1 || arguments[0] != values[0]) return false;
        if (format == typeof(ListSerializers<>))
            return shape == typeof(List<>) || shape == typeof(IReadOnlyList<>) || shape == typeof(IReadOnlyCollection<>) ||
                shape == typeof(ImmutableList<>);
        if (format == typeof(HashSetSerializer<>))
            return shape == typeof(HashSet<>) || shape == typeof(ImmutableHashSet<>) || shape == typeof(FrozenSet<>);
        return format == typeof(SortedSetSerializer<>) && shape == typeof(SortedSet<>) ||
            format == typeof(QueueSerializer<>) && shape == typeof(Queue<>);
    }

    internal static bool TryDictionaryType(Type type, out Type? key, out Type? value)
    {
        key = null; value = null;
        if (!type.IsGenericType) return false;
        var definition = type.GetGenericTypeDefinition();
        if (definition != typeof(Dictionary<,>) && definition != typeof(SortedDictionary<,>) &&
            definition != typeof(IReadOnlyDictionary<,>) && definition != typeof(FrozenDictionary<,>)) return false;
        var arguments = type.GetGenericArguments(); key = arguments[0]; value = arguments[1];
        return true;
    }

    internal static bool TryDictionaryRuntimeType(Type type, out Type? key, out Type? value)
    {
        key = null; value = null;
        if (type == typeof(NPCBlackboard)) { key = typeof(string); value = typeof(object); return true; }
        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Dictionary<,>) || definition == typeof(SortedDictionary<,>))
                return TryDictionaryType(type, out key, out value);
        }
        // FrozenDictionary uses private BCL implementations. Inspect public base-type identity,
        // never their storage; require the BCL assembly so a content subclass is not trusted.
        if (type.Assembly != typeof(FrozenDictionary<,>).Assembly) return false;
        for (var current = type; current != null; current = current.BaseType)
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(FrozenDictionary<,>))
                return TryDictionaryType(current, out key, out value);
        return false;
    }

    internal static bool TrySequenceType(Type type, out Type? element, out bool ordered)
    {
        element = null; ordered = false;
        if (type.IsArray)
        {
            element = type.GetElementType(); ordered = type.IsSZArray;
            return true;
        }
        if (!type.IsGenericType) return false;
        var definition = type.GetGenericTypeDefinition();
        ordered = definition == typeof(List<>) || definition == typeof(IReadOnlyList<>) ||
            definition == typeof(IReadOnlyCollection<>) || definition == typeof(ImmutableList<>) || definition == typeof(Queue<>);
        if (!ordered && definition != typeof(HashSet<>) && definition != typeof(SortedSet<>) &&
            definition != typeof(ImmutableHashSet<>) && definition != typeof(FrozenSet<>)) return false;
        element = type.GetGenericArguments()[0];
        return true;
    }

    internal static bool IsSequenceRuntimeType(Type type) => type.IsSZArray || type.IsGenericType &&
        (type.GetGenericTypeDefinition() == typeof(List<>) || type.GetGenericTypeDefinition() == typeof(ImmutableList<>) ||
         type.GetGenericTypeDefinition() == typeof(Queue<>));

    internal static KsProcgenCollectionReadStatus TrySequence(object collection, int index,
        KsProcgenReferenceReadbackWork work, out object? value, out Type? element)
    {
        value = null; element = null;
        if (!IsSequenceRuntimeType(collection.GetType()) || !TrySequenceType(collection.GetType(), out element, out _))
            return KsProcgenCollectionReadStatus.Unsupported;
        var read = SequenceReaders.GetOrAdd(element!, static type =>
            SequenceMethod.MakeGenericMethod(type).CreateDelegate<SequenceRead>());
        return read(collection, index, work, out value);
    }

    private static KsProcgenCollectionReadStatus ReadSequence<T>(object collection, int index,
        KsProcgenReferenceReadbackWork work, out object? value)
    {
        value = null;
        if (!work.Spend()) return KsProcgenCollectionReadStatus.BudgetExceeded;
        if (index < 0) return KsProcgenCollectionReadStatus.Unsupported;
        switch (collection)
        {
            case T[] array:
                if (index >= array.Length) return KsProcgenCollectionReadStatus.Missing;
                value = array[index]; break;
            case List<T> list when collection.GetType() == typeof(List<T>):
                if (index >= list.Count) return KsProcgenCollectionReadStatus.Missing;
                value = list[index]; break;
            case ImmutableList<T> immutable when collection.GetType() == typeof(ImmutableList<T>):
                if (index >= immutable.Count) return KsProcgenCollectionReadStatus.Missing;
                if (!work.Spend(amount: immutable.Count)) return KsProcgenCollectionReadStatus.BudgetExceeded;
                value = immutable[index]; break;
            case Queue<T> queue when collection.GetType() == typeof(Queue<T>):
                if (index >= queue.Count) return KsProcgenCollectionReadStatus.Missing;
                var entries = queue.GetEnumerator();
                try
                {
                    for (var position = 0; position <= index; position++)
                    {
                        if (!work.Spend()) return KsProcgenCollectionReadStatus.BudgetExceeded;
                        if (!entries.MoveNext()) return KsProcgenCollectionReadStatus.Missing;
                    }
                    value = entries.Current;
                }
                finally { entries.Dispose(); }
                break;
            default: return KsProcgenCollectionReadStatus.Unsupported;
        }
        return KsProcgenCollectionReadStatus.Found;
    }

    internal static KsProcgenCollectionReadStatus TryDictionary(object collection, object key,
        KsProcgenReferenceReadbackWork work, out object? value)
    {
        value = null;
        if (collection is NPCBlackboard blackboard) return BlackboardEntry(blackboard, key, work, out value);
        if (!TryDictionaryRuntimeType(collection.GetType(), out var keyType, out var valueType))
            return KsProcgenCollectionReadStatus.Unsupported;
        var read = DictionaryReaders.GetOrAdd((keyType!, valueType!), static types =>
            DictionaryMethod.MakeGenericMethod(types.Key, types.Value).CreateDelegate<DictionaryRead>());
        return read(collection, key, work, out value);
    }

    private static KsProcgenCollectionReadStatus ReadDictionary<TKey, TValue>(object collection, object key,
        KsProcgenReferenceReadbackWork work, out object? value) where TKey : notnull
    {
        value = null;
        if (!work.Spend()) return KsProcgenCollectionReadStatus.BudgetExceeded;
        if (key is not TKey typedKey) return KsProcgenCollectionReadStatus.Unsupported;
        bool found;
        TValue? child;
        switch (collection)
        {
            case Dictionary<TKey, TValue> dictionary when collection.GetType() == typeof(Dictionary<TKey, TValue>):
                if (!DefaultEquality<TKey>(dictionary.Comparer)) return KsProcgenCollectionReadStatus.Unsupported;
                if (!work.Spend(amount: dictionary.Count)) return KsProcgenCollectionReadStatus.BudgetExceeded;
                found = dictionary.TryGetValue(typedKey, out child); break;
            case SortedDictionary<TKey, TValue> sorted when collection.GetType() == typeof(SortedDictionary<TKey, TValue>):
                if (!ReferenceEquals(sorted.Comparer, Comparer<TKey>.Default)) return KsProcgenCollectionReadStatus.Unsupported;
                if (!work.Spend(amount: sorted.Count)) return KsProcgenCollectionReadStatus.BudgetExceeded;
                found = sorted.TryGetValue(typedKey, out child); break;
            case FrozenDictionary<TKey, TValue> frozen:
                if (!DefaultEquality<TKey>(frozen.Comparer)) return KsProcgenCollectionReadStatus.Unsupported;
                if (!work.Spend(amount: frozen.Count)) return KsProcgenCollectionReadStatus.BudgetExceeded;
                found = frozen.TryGetValue(typedKey, out child); break;
            default: return KsProcgenCollectionReadStatus.Unsupported;
        }
        value = child;
        return found ? KsProcgenCollectionReadStatus.Found : KsProcgenCollectionReadStatus.Missing;
    }

    private static bool DefaultEquality<TKey>(IEqualityComparer<TKey> comparer) =>
        ReferenceEquals(comparer, EqualityComparer<TKey>.Default) ||
        typeof(TKey) == typeof(string) && ReferenceEquals(comparer, StringComparer.Ordinal);
}
