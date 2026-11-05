using System.Collections.Immutable;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Generic;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;

namespace Content.Server._KS14.Procedural;

internal sealed class KsProcgenGuardedListWriter<T> :
    ITypeWriter<Queue<T>>,
    ITypeWriter<List<T>>,
    ITypeWriter<IReadOnlyList<T>>,
    ITypeWriter<IReadOnlyCollection<T>>,
    ITypeWriter<ImmutableList<T>>
{
    public KsProcgenGuardedListWriter() { }

    public DataNode Write(ISerializationManager serializationManager, List<T> value,
        IDependencyCollection dependencies, bool alwaysWrite = false, ISerializationContext? context = null)
    {
        using var scope = (context as IKsProcgenNativeInputGuardContext)?.InputGuard?.Enter(value, value.Count);
        return serializationManager.WriteValue<List<T>, ListSerializers<T>>(value, alwaysWrite: alwaysWrite, context: context, notNullableOverride: true);
    }

    public DataNode Write(ISerializationManager serializationManager, IReadOnlyList<T> value,
        IDependencyCollection dependencies, bool alwaysWrite = false, ISerializationContext? context = null)
    {
        using var scope = (context as IKsProcgenNativeInputGuardContext)?.InputGuard?.Enter(value, value.Count);
        return serializationManager.WriteValue<IReadOnlyList<T>, ListSerializers<T>>(value, alwaysWrite: alwaysWrite, context: context, notNullableOverride: true);
    }

    public DataNode Write(ISerializationManager serializationManager, IReadOnlyCollection<T> value,
        IDependencyCollection dependencies, bool alwaysWrite = false, ISerializationContext? context = null)
    {
        using var scope = (context as IKsProcgenNativeInputGuardContext)?.InputGuard?.Enter(value, value.Count);
        return serializationManager.WriteValue<IReadOnlyCollection<T>, ListSerializers<T>>(value, alwaysWrite: alwaysWrite, context: context, notNullableOverride: true);
    }

    public DataNode Write(ISerializationManager serializationManager, ImmutableList<T> value,
        IDependencyCollection dependencies, bool alwaysWrite = false, ISerializationContext? context = null)
    {
        using var scope = (context as IKsProcgenNativeInputGuardContext)?.InputGuard?.Enter(value, value.Count);
        return serializationManager.WriteValue<ImmutableList<T>, ListSerializers<T>>(value, alwaysWrite: alwaysWrite, context: context, notNullableOverride: true);
    }

    public DataNode Write(ISerializationManager serializationManager, Queue<T> value,
        IDependencyCollection dependencies, bool alwaysWrite = false, ISerializationContext? context = null)
    {
        using var scope = (context as IKsProcgenNativeInputGuardContext)?.InputGuard?.Enter(value, value.Count);
        return serializationManager.WriteValue<Queue<T>, QueueSerializer<T>>(value, alwaysWrite: alwaysWrite, context: context, notNullableOverride: true);
    }
}
