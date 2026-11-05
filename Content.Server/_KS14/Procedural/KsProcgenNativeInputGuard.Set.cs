using System.Collections.Frozen;
using System.Collections.Immutable;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Generic;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;

namespace Content.Server._KS14.Procedural;

internal sealed class KsProcgenGuardedSetWriter<T> :
    ITypeWriter<SortedSet<T>>,
    ITypeWriter<HashSet<T>>,
    ITypeWriter<FrozenSet<T>>,
    ITypeWriter<ImmutableHashSet<T>>
{
    public KsProcgenGuardedSetWriter() { }

    public DataNode Write(ISerializationManager serializationManager, HashSet<T> value,
        IDependencyCollection dependencies, bool alwaysWrite = false, ISerializationContext? context = null)
    {
        using var scope = (context as IKsProcgenNativeInputGuardContext)?.InputGuard?.Enter(value, value.Count);
        return serializationManager.WriteValue<HashSet<T>, HashSetSerializer<T>>(value, alwaysWrite: alwaysWrite, context: context, notNullableOverride: true);
    }

    public DataNode Write(ISerializationManager serializationManager, FrozenSet<T> value,
        IDependencyCollection dependencies, bool alwaysWrite = false, ISerializationContext? context = null)
    {
        using var scope = (context as IKsProcgenNativeInputGuardContext)?.InputGuard?.Enter(value, value.Count);
        return serializationManager.WriteValue<FrozenSet<T>, HashSetSerializer<T>>(value, alwaysWrite: alwaysWrite, context: context, notNullableOverride: true);
    }

    public DataNode Write(ISerializationManager serializationManager, ImmutableHashSet<T> value,
        IDependencyCollection dependencies, bool alwaysWrite = false, ISerializationContext? context = null)
    {
        using var scope = (context as IKsProcgenNativeInputGuardContext)?.InputGuard?.Enter(value, value.Count);
        return serializationManager.WriteValue<ImmutableHashSet<T>, HashSetSerializer<T>>(value, alwaysWrite: alwaysWrite, context: context, notNullableOverride: true);
    }

    public DataNode Write(ISerializationManager serializationManager, SortedSet<T> value,
        IDependencyCollection dependencies, bool alwaysWrite = false, ISerializationContext? context = null)
    {
        using var scope = (context as IKsProcgenNativeInputGuardContext)?.InputGuard?.Enter(value, value.Count);
        return serializationManager.WriteValue<SortedSet<T>, SortedSetSerializer<T>>(value, alwaysWrite: alwaysWrite, context: context, notNullableOverride: true);
    }
}
