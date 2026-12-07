using Content.Server.NPC;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Reflection;

namespace Content.Server._KS14.Procedural;

internal static partial class KsProcgenNativeCollectionStorage
{
    private delegate KsProcgenCollectionReadStatus CountRead(object collection, out int count);
    private static readonly MethodInfo SequenceCountMethod = typeof(KsProcgenNativeCollectionStorage)
        .GetMethod(nameof(CountSequence), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo DictionaryCountMethod = typeof(KsProcgenNativeCollectionStorage)
        .GetMethod(nameof(CountDictionary), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo SetCountMethod = typeof(KsProcgenNativeCollectionStorage)
        .GetMethod(nameof(CountSet), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly ConcurrentDictionary<Type, CountRead> SequenceCounters = new();
    private static readonly ConcurrentDictionary<(Type Key, Type Value), CountRead> DictionaryCounters = new();
    private static readonly ConcurrentDictionary<Type, CountRead> SetCounters = new();

    internal static KsProcgenCollectionReadStatus TryCount(object collection, KsProcgenMapReferenceShapeKind kind,
        KsProcgenReferenceReadbackWork work, out int count)
    {
        count = 0;
        if (!work.Spend()) return KsProcgenCollectionReadStatus.BudgetExceeded;
        var type = collection.GetType();
        if (collection is NPCBlackboard blackboard)
            return kind == KsProcgenMapReferenceShapeKind.Dictionary ? BlackboardCount(blackboard, work, out count) :
                KsProcgenCollectionReadStatus.Unsupported;
        CountRead read;
        switch (kind)
        {
            case KsProcgenMapReferenceShapeKind.Sequence:
                if (!IsSequenceRuntimeType(type) || !TrySequenceType(type, out var element, out _))
                    return KsProcgenCollectionReadStatus.Unsupported;
                read = SequenceCounters.GetOrAdd(element!, static argument =>
                    SequenceCountMethod.MakeGenericMethod(argument).CreateDelegate<CountRead>());
                break;
            case KsProcgenMapReferenceShapeKind.Dictionary:
                if (!TryDictionaryRuntimeType(type, out var key, out var value)) return KsProcgenCollectionReadStatus.Unsupported;
                read = DictionaryCounters.GetOrAdd((key!, value!), static arguments =>
                    DictionaryCountMethod.MakeGenericMethod(arguments.Key, arguments.Value).CreateDelegate<CountRead>());
                break;
            case KsProcgenMapReferenceShapeKind.Set:
                if (!TrySetRuntimeType(type, out var member)) return KsProcgenCollectionReadStatus.Unsupported;
                read = SetCounters.GetOrAdd(member!, static argument =>
                    SetCountMethod.MakeGenericMethod(argument).CreateDelegate<CountRead>());
                break;
            default: return KsProcgenCollectionReadStatus.Unsupported;
        }
        return read(collection, out count);
    }

    private static KsProcgenCollectionReadStatus CountSequence<T>(object collection, out int count)
    {
        count = 0;
        switch (collection)
        {
            case T[] array: count = array.Length; break;
            case List<T> list when collection.GetType() == typeof(List<T>): count = list.Count; break;
            case ImmutableList<T> immutable when collection.GetType() == typeof(ImmutableList<T>): count = immutable.Count; break;
            case Queue<T> queue when collection.GetType() == typeof(Queue<T>): count = queue.Count; break;
            default: return KsProcgenCollectionReadStatus.Unsupported;
        }
        return KsProcgenCollectionReadStatus.Found;
    }

    private static KsProcgenCollectionReadStatus CountDictionary<TKey, TValue>(object collection, out int count) where TKey : notnull
    {
        count = 0;
        switch (collection)
        {
            case Dictionary<TKey, TValue> dictionary when collection.GetType() == typeof(Dictionary<TKey, TValue>):
                if (!DefaultEquality<TKey>(dictionary.Comparer)) return KsProcgenCollectionReadStatus.Unsupported;
                count = dictionary.Count; break;
            case SortedDictionary<TKey, TValue> sorted when collection.GetType() == typeof(SortedDictionary<TKey, TValue>):
                if (!ReferenceEquals(sorted.Comparer, Comparer<TKey>.Default)) return KsProcgenCollectionReadStatus.Unsupported;
                count = sorted.Count; break;
            case FrozenDictionary<TKey, TValue> frozen:
                if (!DefaultEquality<TKey>(frozen.Comparer)) return KsProcgenCollectionReadStatus.Unsupported;
                count = frozen.Count; break;
            default: return KsProcgenCollectionReadStatus.Unsupported;
        }
        return KsProcgenCollectionReadStatus.Found;
    }

    private static KsProcgenCollectionReadStatus CountSet<T>(object collection, out int count)
    {
        count = 0;
        switch (collection)
        {
            case HashSet<T> set when collection.GetType() == typeof(HashSet<T>):
                if (!DefaultEquality<T>(set.Comparer)) return KsProcgenCollectionReadStatus.Unsupported;
                count = set.Count; break;
            case SortedSet<T> sorted when collection.GetType() == typeof(SortedSet<T>):
                if (!ReferenceEquals(sorted.Comparer, Comparer<T>.Default)) return KsProcgenCollectionReadStatus.Unsupported;
                count = sorted.Count; break;
            case ImmutableHashSet<T> immutable when collection.GetType() == typeof(ImmutableHashSet<T>):
                if (!DefaultEquality<T>(immutable.KeyComparer)) return KsProcgenCollectionReadStatus.Unsupported;
                count = immutable.Count; break;
            case FrozenSet<T> frozen:
                if (!DefaultEquality<T>(frozen.Comparer)) return KsProcgenCollectionReadStatus.Unsupported;
                count = frozen.Count; break;
            default: return KsProcgenCollectionReadStatus.Unsupported;
        }
        return KsProcgenCollectionReadStatus.Found;
    }
}
