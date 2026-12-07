using Robust.Shared.Containers;

namespace Content.Server._KS14.Procedural;

/// <summary>
/// Known pure public accessors for native serialized reference storage. This is deliberately
/// limited to concrete native types; arbitrary user getters never become reference readback.
/// </summary>
internal static class KsProcgenNativeReferenceAccess
{
    internal static bool Supports(Type ownerType, KsProcgenDataFieldSchema field) =>
        !field.Include && field.CustomSerializer == null &&
        (ownerType == typeof(TransformComponent) && field.MemberName == "_parent" && field.Tag == "parent" &&
            field.FieldType == typeof(EntityUid) ||
        ownerType == typeof(Container) && field.MemberName == "_containerList" && field.Tag == "ents" &&
            field.FieldType == typeof(List<EntityUid>) ||
        ownerType == typeof(ContainerSlot) && field.MemberName == nameof(ContainerSlot.ContainedEntity) && field.Tag == "ent" &&
            field.FieldType == typeof(EntityUid?));

    internal static bool TryRead(object owner, KsProcgenDataFieldSchema field, out object? value)
    {
        value = null;
        if (!Supports(owner.GetType(), field)) return false;
        value = owner switch
        {
            TransformComponent transform => transform.ParentUid,
            Container container => container.ContainedEntities,
            ContainerSlot slot => slot.ContainedEntity,
            _ => null,
        };
        return true;
    }
}
