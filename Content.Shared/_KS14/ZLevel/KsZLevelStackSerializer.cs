using Robust.Shared.EntitySerialization;
using Robust.Shared.IoC;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;

namespace Content.Shared._KS14.ZLevel;

/// <summary>
///     Saves and loads a z-level's stack as the list of the z-levels in it, bottom first, for map files. The engine
///         has no serializer for a <see cref="LinkedList{T}"/> at all, so a map holding a z-level could not be saved.
/// </summary>
/// <remarks>
///     <para>
///         Only the members saved in the same file are written: a reference to anything else would log an error and
///             load as nothing, and so a z-level saved on its own comes back on its own. Saving every map of a stack
///             together keeps the whole stack.
///     </para>
///     <para>
///         What is read is only a list of entities: the components they would be paired with are not there yet while a
///             file is being read, so each member's component is a placeholder until
///             <see cref="KsZLevelSystem"/> builds the stack at <see cref="ComponentInit"/>, when every component of
///             the file exists.
///     </para>
///     <para>
///         A copy of a stack is an empty one: a copied component is a new z-level, never a second member of the stack
///             it was copied from.
///     </para>
/// </remarks>
[TypeSerializer]
public sealed class KsZLevelStackSerializer :
    ITypeSerializer<LinkedList<Entity<KsZLevelComponent>>, SequenceDataNode>,
    ITypeCopier<LinkedList<Entity<KsZLevelComponent>>>
{
    public DataNode Write(
        ISerializationManager serializationManager,
        LinkedList<Entity<KsZLevelComponent>> value,
        IDependencyCollection dependencies,
        bool alwaysWrite = false,
        ISerializationContext? context = null)
    {
        var sequence = new SequenceDataNode();

        // Not a file being written: nothing here can name an entity.
        if (context is not EntitySerializer entitySerializer)
            return sequence;

        foreach (var member in value)
        {
            if (entitySerializer.YamlUidMap.ContainsKey(member.Owner))
                sequence.Add(serializationManager.WriteValue(member.Owner, alwaysWrite, context));
        }

        return sequence;
    }

    public LinkedList<Entity<KsZLevelComponent>> Read(
        ISerializationManager serializationManager,
        SequenceDataNode node,
        IDependencyCollection dependencies,
        SerializationHookContext hookCtx,
        ISerializationContext? context = null,
        ISerializationManager.InstantiationDelegate<LinkedList<Entity<KsZLevelComponent>>>? instanceProvider = null)
    {
        var stack = instanceProvider != null ? instanceProvider() : new LinkedList<Entity<KsZLevelComponent>>();
        stack.Clear();

        foreach (var memberNode in node.Sequence)
        {
            var memberUid = serializationManager.Read<EntityUid>(memberNode, hookCtx, context);
            if (memberUid.IsValid())
                stack.AddLast(new Entity<KsZLevelComponent>(memberUid, null!));
        }

        return stack;
    }

    public ValidationNode Validate(
        ISerializationManager serializationManager,
        SequenceDataNode node,
        IDependencyCollection dependencies,
        ISerializationContext? context = null)
    {
        var members = new List<ValidationNode>();
        foreach (var memberNode in node.Sequence)
        {
            members.Add(serializationManager.ValidateNode<EntityUid>(memberNode, context));
        }

        return new ValidatedSequenceNode(members);
    }

    public void CopyTo(
        ISerializationManager serializationManager,
        LinkedList<Entity<KsZLevelComponent>> source,
        ref LinkedList<Entity<KsZLevelComponent>> target,
        IDependencyCollection dependencies,
        SerializationHookContext hookCtx,
        ISerializationContext? context = null)
    {
        target.Clear();
    }
}
