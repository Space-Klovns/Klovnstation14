using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;

namespace Content.Server._KS14.Procedural;

internal interface IKsProcgenGuardedArrayWriter { }

/// <summary>
/// The native vector-array contract is a sequence of ordinary context-written elements. Its root
/// writer is private, so this explicit content adapter preserves that contract through public APIs.
/// </summary>
internal sealed class KsProcgenGuardedArrayWriter<T> : ITypeWriter<T[]>, IKsProcgenGuardedArrayWriter
{
    public KsProcgenGuardedArrayWriter() { }

    public DataNode Write(ISerializationManager serializationManager, T[] value,
        IDependencyCollection dependencies, bool alwaysWrite = false, ISerializationContext? context = null)
    {
        using var scope = (context as IKsProcgenNativeInputGuardContext)?.InputGuard?.Enter(value, value.Length);
        var sequence = new SequenceDataNode(value.Length);
        foreach (var item in value)
            sequence.Add(serializationManager.WriteValue(item, alwaysWrite: alwaysWrite, context: context));
        return sequence;
    }
}
