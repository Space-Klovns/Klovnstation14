using System.Collections.Concurrent;
using System.Reflection;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenNodeValidationSystem
{
    private sealed partial class Visitor
    {
        private delegate ValidationNode? ContextDispatch(ISerializationManager serialization, DataNode node,
            ISerializationContext context, IDependencyCollection dependencies);
        private delegate ValidationNode CustomDispatch(object codec, ISerializationManager serialization, DataNode node,
            ISerializationContext context, IDependencyCollection dependencies);
        private static readonly MethodInfo ContextMethod = typeof(Visitor)
            .GetMethod(nameof(ContextValidation), BindingFlags.NonPublic | BindingFlags.Static)!;
        private static readonly MethodInfo CustomMethod = typeof(Visitor)
            .GetMethod(nameof(CustomValidation), BindingFlags.NonPublic | BindingFlags.Static)!;
        private static readonly ConcurrentDictionary<(Type Type, Type Node), ContextDispatch> ContextDispatchers = new();
        private static readonly ConcurrentDictionary<(Type Type, Type Node), CustomDispatch> CustomDispatchers = new();
        private readonly Dictionary<Type, object> _codecInstances = new();

        private bool TryContext(Type type, DataNode node, out ValidationNode? result)
        {
            var dispatch = ContextDispatchers.GetOrAdd((type, node.GetType()), static pair =>
                ContextMethod.MakeGenericMethod(pair.Type, pair.Node).CreateDelegate<ContextDispatch>());
            result = dispatch(owner._serialization, node, context, owner._dependencies);
            owner._readOperations.ReadCheckpoint();
            return result != null;
        }

        private static ValidationNode? ContextValidation<T, TNode>(ISerializationManager serialization, DataNode node,
            ISerializationContext context, IDependencyCollection dependencies) where TNode : DataNode =>
            context.SerializerProvider.TryGetTypeNodeSerializer<ITypeValidator<T, TNode>, T, TNode>(out var validator)
                ? validator.Validate(serialization, (TNode) node, dependencies, context) : null;

        private bool TryCustom(Type type, DataNode node, Type codecType, out ValidationNode? result)
        {
            result = null;
            var validatorType = typeof(ITypeValidator<,>).MakeGenericType(type, node.GetType());
            if (!validatorType.IsAssignableFrom(codecType)) return false;
            if (!_codecInstances.TryGetValue(codecType, out var codec))
            {
                codec = _customCodecs.RegisterSerializer(codecType);
                owner._readOperations.ReadCheckpoint();
                if (codec == null) return false;
                _codecInstances.Add(codecType, codec);
            }
            var dispatch = CustomDispatchers.GetOrAdd((type, node.GetType()), static pair =>
                CustomMethod.MakeGenericMethod(pair.Type, pair.Node).CreateDelegate<CustomDispatch>());
            result = dispatch(codec, owner._serialization, node, context, owner._dependencies);
            owner._readOperations.ReadCheckpoint();
            if (KsProcgenStaticTimeOffsetCodec.Matches(type, codecType))
            {
                result = CheckResult(result, node, spend, maximumDepth);
                if (result.Valid && !KsProcgenStaticTimeOffsetCodec.EncodedZero(node))
                    result = new Robust.Shared.Serialization.Markdown.Validation.ErrorNode(node,
                        "UnsupportedStaticTimeOffset: Native prototype/pre-init loading cannot preserve this clock value.");
            }
            if (KsProcgenConstructionNodeCodec.Matches(type, codecType) && node is Robust.Shared.Serialization.Markdown.Value.ValueDataNode)
            {
                // Native construction validation requires a concrete entity prototype. Retain
                // that check, then observe the exact same ID through the typed context.
                result = CheckResult(result, node, spend, maximumDepth);
                if (result.Valid && TryContext(typeof(Robust.Shared.Prototypes.EntProtoId), node, out var entityReference))
                    result = entityReference;
            }
            if (KsProcgenNativeObservedCodec.Matches(type, codecType))
            {
                // Explicit native reference codecs bypass contextual observers. Keep their actual validity
                // checks, then observe the same supported scalar through this capture's context.
                // Never call Valid on a callback-owned result before passive bounded admission.
                result = CheckResult(result, node, spend, maximumDepth);
                if (result.Valid && TryContext(type, node, out var observed)) result = observed;
            }
            return true;
        }

        private static ValidationNode CustomValidation<T, TNode>(object codec, ISerializationManager serialization,
            DataNode node, ISerializationContext context, IDependencyCollection dependencies) where TNode : DataNode =>
            ((ITypeValidator<T, TNode>) codec).Validate(serialization, (TNode) node, dependencies, context);
    }
}
