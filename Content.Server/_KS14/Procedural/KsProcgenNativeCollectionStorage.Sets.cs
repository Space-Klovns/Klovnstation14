using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Reflection;
using Robust.Shared.Map;

namespace Content.Server._KS14.Procedural;

internal static partial class KsProcgenNativeCollectionStorage
{
    private delegate KsProcgenCollectionReadStatus SetRead(object collection, IReadOnlySet<object?> expected,
        KsProcgenReferenceReadbackWork work);
    private static readonly MethodInfo SetMethod = typeof(KsProcgenNativeCollectionStorage)
        .GetMethod(nameof(ReadSet), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly ConcurrentDictionary<Type, SetRead> SetReaders = new();

    internal static bool ScalarWorldReference(Type declaredType)
    {
        var type = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
        return type == typeof(EntityUid) || type == typeof(NetEntity) || type == typeof(MapId);
    }

    internal static bool IsSetDeclaration(Type type)
    {
        if (!type.IsGenericType) return false;
        var definition = type.GetGenericTypeDefinition();
        return definition == typeof(HashSet<>) || definition == typeof(SortedSet<>) ||
            definition == typeof(ImmutableHashSet<>) || definition == typeof(FrozenSet<>);
    }

    internal static bool TrySetRuntimeType(Type type, out Type? element)
    {
        element = null;
        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(HashSet<>) || definition == typeof(SortedSet<>) || definition == typeof(ImmutableHashSet<>))
            { element = type.GetGenericArguments()[0]; return true; }
        }
        if (type.Assembly != typeof(FrozenSet<>).Assembly) return false;
        for (var current = type; current != null; current = current.BaseType)
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(FrozenSet<>))
            { element = current.GetGenericArguments()[0]; return true; }
        return false;
    }

    internal static KsProcgenCollectionReadStatus VerifyScalarSet(object collection, IReadOnlySet<object?> expected,
        KsProcgenReferenceReadbackWork work)
    {
        if (!TrySetRuntimeType(collection.GetType(), out var element) || !ScalarWorldReference(element!))
            return KsProcgenCollectionReadStatus.Unsupported;
        var read = SetReaders.GetOrAdd(element!, static type => SetMethod.MakeGenericMethod(type).CreateDelegate<SetRead>());
        return read(collection, expected, work);
    }

    private static KsProcgenCollectionReadStatus ReadSet<T>(object collection, IReadOnlySet<object?> expected,
        KsProcgenReferenceReadbackWork work)
    {
        if (!work.Spend()) return KsProcgenCollectionReadStatus.BudgetExceeded;
        IEnumerable<T> values;
        int count;
        switch (collection)
        {
            case HashSet<T> set when collection.GetType() == typeof(HashSet<T>):
                if (!DefaultEquality<T>(set.Comparer)) return KsProcgenCollectionReadStatus.Unsupported;
                values = set; count = set.Count; break;
            case SortedSet<T> sorted when collection.GetType() == typeof(SortedSet<T>):
                if (!ReferenceEquals(sorted.Comparer, Comparer<T>.Default)) return KsProcgenCollectionReadStatus.Unsupported;
                values = sorted; count = sorted.Count; break;
            case ImmutableHashSet<T> immutable when collection.GetType() == typeof(ImmutableHashSet<T>):
                if (!DefaultEquality<T>(immutable.KeyComparer)) return KsProcgenCollectionReadStatus.Unsupported;
                values = immutable; count = immutable.Count; break;
            case FrozenSet<T> frozen:
                if (!DefaultEquality<T>(frozen.Comparer)) return KsProcgenCollectionReadStatus.Unsupported;
                values = frozen; count = frozen.Count; break;
            default: return KsProcgenCollectionReadStatus.Unsupported;
        }
        if (count != expected.Count) return KsProcgenCollectionReadStatus.Missing;
        using var entries = values.GetEnumerator();
        for (var index = 0; index < count; index++)
        {
            if (!work.Spend()) return KsProcgenCollectionReadStatus.BudgetExceeded;
            if (!entries.MoveNext() || !expected.Contains(entries.Current)) return KsProcgenCollectionReadStatus.Missing;
        }
        if (!work.Spend()) return KsProcgenCollectionReadStatus.BudgetExceeded;
        return entries.MoveNext() ? KsProcgenCollectionReadStatus.Missing : KsProcgenCollectionReadStatus.Found;
    }
}
