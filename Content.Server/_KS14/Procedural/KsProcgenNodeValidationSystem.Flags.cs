using System.Collections.Concurrent;
using System.Reflection;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenNodeValidationSystem
{
    private sealed partial class Visitor
    {
        private delegate ValidationNode FlagSequenceDispatch(ISerializationManager serialization,
            SequenceDataNode node, IDependencyCollection dependencies, ISerializationContext context);
        private static readonly MethodInfo FlagSequenceMethod = typeof(Visitor)
            .GetMethod(nameof(ValidateFlagSequence), BindingFlags.NonPublic | BindingFlags.Static)!;
        private static readonly ConcurrentDictionary<Type, FlagSequenceDispatch> FlagSequenceDispatchers = new();

        private ValidationNode FlagSequence(Type codec, SequenceDataNode node, int depth)
        {
            // The native codec declares a sequence reader and a public sequence Validate
            // method, but no ITypeValidator<int, SequenceDataNode>. Admit its bounded loop
            // explicitly before calling that exact public implementation.
            foreach (var unused in node)
                if (!spend() || depth + 1 > maximumDepth)
                    return new ErrorNode(node, "Scoped flag-sequence work/depth allowance exhausted.");
            var dispatch = FlagSequenceDispatchers.GetOrAdd(codec.GetGenericArguments()[0], static tag =>
                FlagSequenceMethod.MakeGenericMethod(tag).CreateDelegate<FlagSequenceDispatch>());
            var result = dispatch(owner._serialization, node, owner._dependencies, context);
            owner._readOperations.ReadCheckpoint();
            return result;
        }

        private static ValidationNode ValidateFlagSequence<TTag>(ISerializationManager serialization,
            SequenceDataNode node, IDependencyCollection dependencies, ISerializationContext context) =>
            new FlagSerializer<TTag>().Validate(serialization, node, dependencies, context: context);
    }
}
