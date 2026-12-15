using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;

namespace Content.Shared._KS14.Serialization;

/// <summary>
///     <see cref="TimeOffsetSerializer"/> for the values of a dictionary: each absolute time is saved relative to
///         the current time and read back relative to the loading server's, so a map save keeps how long ago each
///         one was. Read as zero in prototypes and on maps that aren't initialised, as the engine's serializer is;
///         set real times on map init.
/// </summary>
public sealed class KsTimeOffsetDictionarySerializer<TKey> :
    ITypeSerializer<Dictionary<TKey, TimeSpan>, MappingDataNode>,
    ITypeCopyCreator<Dictionary<TKey, TimeSpan>>
    where TKey : notnull
{
    private static readonly TimeOffsetSerializer TimeOffset = new();

    public ValidationNode Validate(ISerializationManager serializationManager,
        MappingDataNode node,
        IDependencyCollection dependencies,
        ISerializationContext? context = null)
    {
        var mapping = new Dictionary<ValidationNode, ValidationNode>();
        foreach (var (key, valueNode) in node.Children)
        {
            var keyNode = node.GetKeyNode(key);
            var keyValidation = serializationManager.ValidateNode<TKey>(keyNode, context);
            var valueValidation = valueNode is ValueDataNode value
                ? TimeOffset.Validate(serializationManager, value, dependencies, context)
                : new ErrorNode(valueNode, "Expected a number of seconds");

            mapping.Add(keyValidation, valueValidation);
        }

        return new ValidatedMappingNode(mapping);
    }

    public Dictionary<TKey, TimeSpan> Read(ISerializationManager serializationManager,
        MappingDataNode node,
        IDependencyCollection dependencies,
        SerializationHookContext hookCtx,
        ISerializationContext? context = null,
        ISerializationManager.InstantiationDelegate<Dictionary<TKey, TimeSpan>>? instanceProvider = null)
    {
        var dictionary = instanceProvider != null ? instanceProvider() : new Dictionary<TKey, TimeSpan>();
        foreach (var (key, valueNode) in node.Children)
        {
            var readKey = serializationManager.Read<TKey>(node.GetKeyNode(key), hookCtx, context, notNullableOverride: true);
            dictionary[readKey] = TimeOffset.Read(serializationManager, (ValueDataNode)valueNode, dependencies, hookCtx, context);
        }

        return dictionary;
    }

    public DataNode Write(ISerializationManager serializationManager,
        Dictionary<TKey, TimeSpan> value,
        IDependencyCollection dependencies,
        bool alwaysWrite = false,
        ISerializationContext? context = null)
    {
        var mapping = new MappingDataNode();
        foreach (var (key, time) in value)
        {
            if (serializationManager.WriteValue(key, alwaysWrite, context, notNullableOverride: true) is not ValueDataNode keyNode)
                throw new NotSupportedException($"{typeof(TKey)} does not write as a single value");

            mapping.Add(keyNode.Value, TimeOffset.Write(serializationManager, time, dependencies, alwaysWrite, context));
        }

        return mapping;
    }

    public Dictionary<TKey, TimeSpan> CreateCopy(ISerializationManager serializationManager,
        Dictionary<TKey, TimeSpan> source,
        IDependencyCollection dependencies,
        SerializationHookContext hookCtx,
        ISerializationContext? context = null)
    {
        return new Dictionary<TKey, TimeSpan>(source, source.Comparer);
    }
}
