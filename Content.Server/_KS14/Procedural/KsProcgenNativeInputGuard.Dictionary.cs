using System.Collections.Frozen;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Generic;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;

namespace Content.Server._KS14.Procedural;

internal sealed class KsProcgenGuardedDictionaryWriter<TKey, TValue> :
    ITypeWriter<Dictionary<TKey, TValue>>,
    ITypeWriter<SortedDictionary<TKey, TValue>>,
    ITypeWriter<IReadOnlyDictionary<TKey, TValue>>,
    ITypeWriter<FrozenDictionary<TKey, TValue>> where TKey : notnull
{
    public KsProcgenGuardedDictionaryWriter() { }

    public DataNode Write(ISerializationManager serializationManager, Dictionary<TKey, TValue> value,
        IDependencyCollection dependencies, bool alwaysWrite = false, ISerializationContext? context = null)
    {
        using var scope = (context as IKsProcgenNativeInputGuardContext)?.InputGuard?.Enter(value, value.Count, width: 2);
        return serializationManager.WriteValue<Dictionary<TKey, TValue>, DictionarySerializer<TKey, TValue>>(value, alwaysWrite: alwaysWrite, context: context, notNullableOverride: true);
    }

    public DataNode Write(ISerializationManager serializationManager, SortedDictionary<TKey, TValue> value,
        IDependencyCollection dependencies, bool alwaysWrite = false, ISerializationContext? context = null)
    {
        using var scope = (context as IKsProcgenNativeInputGuardContext)?.InputGuard?.Enter(value, value.Count, width: 2);
        return serializationManager.WriteValue<SortedDictionary<TKey, TValue>, DictionarySerializer<TKey, TValue>>(value, alwaysWrite: alwaysWrite, context: context, notNullableOverride: true);
    }

    public DataNode Write(ISerializationManager serializationManager, IReadOnlyDictionary<TKey, TValue> value,
        IDependencyCollection dependencies, bool alwaysWrite = false, ISerializationContext? context = null)
    {
        using var scope = (context as IKsProcgenNativeInputGuardContext)?.InputGuard?.Enter(value, value.Count, width: 2);
        return serializationManager.WriteValue<IReadOnlyDictionary<TKey, TValue>, DictionarySerializer<TKey, TValue>>(value, alwaysWrite: alwaysWrite, context: context, notNullableOverride: true);
    }

    public DataNode Write(ISerializationManager serializationManager, FrozenDictionary<TKey, TValue> value,
        IDependencyCollection dependencies, bool alwaysWrite = false, ISerializationContext? context = null)
    {
        using var scope = (context as IKsProcgenNativeInputGuardContext)?.InputGuard?.Enter(value, value.Count, width: 2);
        return serializationManager.WriteValue<FrozenDictionary<TKey, TValue>, DictionarySerializer<TKey, TValue>>(value, alwaysWrite: alwaysWrite, context: context, notNullableOverride: true);
    }
}
