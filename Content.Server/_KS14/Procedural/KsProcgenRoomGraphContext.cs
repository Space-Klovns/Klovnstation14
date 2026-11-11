using System.Globalization;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;

namespace Content.Server._KS14.Procedural;

/// <summary>One room copy's aliases, resolved strictly through public context codecs.</summary>
internal sealed class KsProcgenRoomGraphContext : ISerializationContext,
    ITypeReader<EntityUid, ValueDataNode>, ITypeReader<NetEntity, ValueDataNode>, ITypeReader<MapId, ValueDataNode>
{
    private readonly EntityManager _entities;
    public Dictionary<int, EntityUid> UidMap { get; } = new();
    public Dictionary<int, MapId> AllocatedMapIds { get; } = new();
    public SerializationManager.SerializerProvider SerializerProvider { get; }
    public bool WritingReadingPrototypes => false;

    public KsProcgenRoomGraphContext(ISerializationManager serialization, EntityManager entities)
    {
        _entities = entities;
        SerializerProvider = new(serialization);
        SerializerProvider.RegisterSerializer(this);
    }

    private EntityUid ReadEntity(ValueDataNode node)
    {
        if (KsProcgenSourceReferenceDefaults.IsDefault(KsProcgenMapReferenceKind.Entity, node)) return EntityUid.Invalid;
        if (!node.IsNull && int.TryParse(node.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var alias) &&
            alias > 0 && UidMap.TryGetValue(alias, out var entityUid) && _entities.EntityExists(entityUid) &&
            !_entities.IsQueuedForDeletion(entityUid)) return entityUid;
        throw new InvalidOperationException("Unbound captured entity reference.");
    }

    EntityUid ITypeReader<EntityUid, ValueDataNode>.Read(ISerializationManager serializationManager, ValueDataNode node,
        IDependencyCollection dependencies, SerializationHookContext hookCtx, ISerializationContext? context,
        ISerializationManager.InstantiationDelegate<EntityUid>? instanceProvider) => ReadEntity(node);

    NetEntity ITypeReader<NetEntity, ValueDataNode>.Read(ISerializationManager serializationManager, ValueDataNode node,
        IDependencyCollection dependencies, SerializationHookContext hookCtx, ISerializationContext? context,
        ISerializationManager.InstantiationDelegate<NetEntity>? instanceProvider) => ReadNetwork(node);

    private NetEntity ReadNetwork(ValueDataNode node)
    {
        if (KsProcgenSourceReferenceDefaults.IsDefault(KsProcgenMapReferenceKind.NetworkEntity, node)) return NetEntity.Invalid;
        var entityUid = ReadEntity(node);
        if (_entities.TryGetNetEntity(entityUid, out var networkEntity)) return networkEntity.Value;
        throw new InvalidOperationException("Unbound captured network entity reference.");
    }

    MapId ITypeReader<MapId, ValueDataNode>.Read(ISerializationManager serializationManager, ValueDataNode node,
        IDependencyCollection dependencies, SerializationHookContext hookCtx, ISerializationContext? context,
        ISerializationManager.InstantiationDelegate<MapId>? instanceProvider) => ReadMap(node);

    private MapId ReadMap(ValueDataNode node)
    {
        // Native map files write a MapId through its owning EntityUid, yielding "invalid"
        // for nullspace. Captured prototype default images use the explicit "nullspace" marker.
        if (KsProcgenSourceReferenceDefaults.IsDefault(KsProcgenMapReferenceKind.Map, node)) return MapId.Nullspace;
        if (!node.IsNull && int.TryParse(node.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var alias) &&
            alias > 0 && AllocatedMapIds.TryGetValue(alias, out var mapId)) return mapId;
        throw new InvalidOperationException("Unbound captured map reference.");
    }

    private static ValidationNode ValidateAlias(ValueDataNode node, Action read)
    {
        try { read(); return new ValidatedValueNode(node); }
        catch (InvalidOperationException exception) { return new ErrorNode(node, exception.Message); }
    }

    ValidationNode ITypeValidator<EntityUid, ValueDataNode>.Validate(ISerializationManager serializationManager,
        ValueDataNode node, IDependencyCollection dependencies, ISerializationContext? context) =>
        ValidateAlias(node, () => ReadEntity(node));

    ValidationNode ITypeValidator<NetEntity, ValueDataNode>.Validate(ISerializationManager serializationManager,
        ValueDataNode node, IDependencyCollection dependencies, ISerializationContext? context) =>
        ValidateAlias(node, () => ReadNetwork(node));

    ValidationNode ITypeValidator<MapId, ValueDataNode>.Validate(ISerializationManager serializationManager,
        ValueDataNode node, IDependencyCollection dependencies, ISerializationContext? context) =>
        ValidateAlias(node, () => ReadMap(node));

}
