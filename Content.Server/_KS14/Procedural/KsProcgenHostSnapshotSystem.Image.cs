using System.IO;
using System.Linq;
using System.Collections.Frozen;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Content.Shared.Sound.Components;
using Robust.Shared.EntitySerialization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;

namespace Content.Server._KS14.Procedural;

/// <summary>Detached native grid document. Its identity gives no placement approval.</summary>
internal sealed record KsProcgenHostGridImage(KsProcgenHostFrame Frame, string CanonicalBody, string Sha256, string StateSha256,
    int GridYamlId, FrozenSet<int> MemberYamlIds, FrozenDictionary<int, EntityUid> SourceMembers,
    int InitializedMembers, int Nodes, int Characters)
{
    internal int Members => MemberYamlIds.Count;
}

public sealed partial class KsProcgenHostSnapshotSystem
{
    [Dependency] private IDependencyCollection _imageDependencies = default!;
    [Dependency] private ISerializationManager _imageSerialization = default!;
    [Dependency] private ITileDefinitionManager _imageTiles = default!;
    [Dependency] private KsProcgenPreviewOperationSystem _imageOperations = default!;

    private static readonly KsProcgenPrototypeManifestLimits HostImageLimits = new()
    {
        MaximumNodes = 262_144,
        MaximumCharacters = 8_388_608,
        MaximumDepth = 64,
    };

    internal bool TryCaptureGridImage(KsProcgenHostSnapshot host, out KsProcgenHostGridImage? image,
        out KsProcgenIssue? issue, CancellationToken cancellationToken = default,
        KsProcgenSourceWorkLedger? work = null)
    {
        image = null;
        try
        {
            return _imageOperations.ObserveRead<KsProcgenHostGridImage>(() =>
            {
                var success = TryCaptureGridImageCore(host, out var captured, out var failure, cancellationToken, work);
                return (success, captured, failure);
            }, out image, out issue, operation: "ProcgenHostGridImage");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Reject("HostImageCancelled", out issue);
        }
        catch (KsProcgenCapturedPrototypeException exception)
        {
            return Reject(exception.Code, out issue);
        }
        catch (Exception exception)
        {
            Log.Debug($"Host grid serialization failed: {exception}");
            return Reject("HostImageNativeFailure", out issue);
        }
    }

    private bool TryCaptureGridImageCore(KsProcgenHostSnapshot host, out KsProcgenHostGridImage? image,
        out KsProcgenIssue? issue, CancellationToken cancellationToken, KsProcgenSourceWorkLedger? work)
    {
        image = null;
        issue = null;
        if (work?.Remaining(KsProcgenSourceWorkKind.ImageCharacters) == 0)
            return Reject("HostedImageWorkBudget", out issue);
        var gridUid = host.Frame.Grid;
        if (!TryComp<MapGridComponent>(gridUid, out var grid) || grid.TileSize != 1 ||
            !TryComp(gridUid, out TransformComponent? transform) || CaptureFrame(gridUid, transform) != host.Frame ||
            _maps.GetFilledTileCount((gridUid, grid)) != host.Terrain.Count)
            return Reject("HostImageFrameDrift", out issue);

        const int maximumMembers = 4096;
        const int maximumComponents = 65_536;
        var members = new HashSet<EntityUid>();
        var pending = new Stack<(EntityUid Uid, EntityUid Parent, int Depth)>();
        var components = 0;
        var initialized = 0;
        var serializer = new EntitySerializer(_imageDependencies, new SerializationOptions
        {
            Category = FileCategory.Grid,
            MissingEntityBehaviour = MissingEntityBehaviour.Error,
        });
        pending.Push((gridUid, host.Frame.Parent, 0));
        while (pending.TryPop(out var entry))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.Depth > 128 || members.Count >= maximumMembers)
                return Reject("HostImageMemberBudget", out issue);
            if (!members.Add(entry.Uid) || !TryComp(entry.Uid, out TransformComponent? xform) ||
                xform.ParentUid != entry.Parent || xform.MapUid != host.Frame.Map ||
                !TryComp(entry.Uid, out MetaDataComponent? metadata) ||
                metadata.EntityLifeStage is < EntityLifeStage.Initialized or >= EntityLifeStage.Terminating ||
                EntityManager.IsQueuedForDeletion(entry.Uid))
                return Reject("HostImageMembershipDrift", out issue);
            // The native serializer repairs this invalid pose in place. Reject it before serialization.
            if (xform.NoLocalRotation && xform.LocalRotation != Angle.Zero)
                return Reject("HostImageInvalidEntityRotation", out issue);
            if (!serializer.IsSerializable((entry.Uid, metadata)) || entry.Uid != gridUid && HasComp<MapGridComponent>(entry.Uid))
                return Reject("HostImageUnserializableMember", out issue);
            if (metadata.EntityLifeStage == EntityLifeStage.MapInitialized)
                initialized++;
            foreach (var _ in AllComps(entry.Uid))
                if (components++ >= maximumComponents)
                    return Reject("HostImageComponentBudget", out issue);
            using var children = xform.ChildEnumerator;
            while (children.MoveNext(out var child))
            {
                if (pending.Count >= maximumMembers - members.Count)
                    return Reject("HostImageMemberBudget", out issue);
                pending.Push((child, entry.Uid, entry.Depth + 1));
            }
        }

        CheckGridReferences(host, members, cancellationToken, work);
        if (work?.Remaining(KsProcgenSourceWorkKind.ImageCharacters) == 0)
            return Reject("HostedImageWorkBudget", out issue);

        serializer.SerializeEntityRecursive(gridUid);
        if (serializer.ErroringEntities.Count != 0 || serializer.GetCategory() != FileCategory.Grid ||
            !serializer.YamlUidMap.TryGetValue(gridUid, out var gridId) || gridId < 1 ||
            serializer.Grids.Count != 1 || serializer.Grids[0] != gridId ||
            !members.SetEquals(serializer.EntityData.Values.Select(entity => entity.Uid)))
            return Reject("HostImageSerializedMembershipMismatch", out issue);
        var node = serializer.Write();
        if (!node.TryGet<MappingDataNode>("meta", out var meta))
            return Reject("HostImageInvalidNativeDocument", out issue);
        // Native export time is informational and changes independently of the host state.
        meta.Remove("time");
        if (!TryWriteHostCanonical(node, HostImageLimits, work, out var body, out var code,
                out var nodes, out var characters, cancellationToken))
            return Reject(code ?? "HostImageCanonicalFailure", out issue);
        if (!SpendHostImageDecode(work, characters))
            return Reject("HostedImageWorkBudget", out issue);
        if (!KsProcgenPrototypeManifestSystem.TryDecodeCanonicalBody(body!, HostImageLimits, out var decoded, out code,
                cancellationToken) || decoded is not MappingDataNode document)
            return Reject(code ?? "HostImageInvalidNativeDocument", out issue);
        var yamlIds = serializer.EntityData.Keys.ToFrozenSet();
        if (!KsProcgenRoomMapCaptureSystem.TryDecodeNativeGrid(document, gridId, yamlIds,
                out var terrain, out issue, cancellationToken))
            return false;
        if (!MatchesTerrain(host, terrain!, cancellationToken))
            return Reject("HostImageSerializedTerrainMismatch", out issue);
        if (CaptureFrame(gridUid, transform) != host.Frame)
            return Reject("HostImageFrameDrift", out issue);
        cancellationToken.ThrowIfCancellationRequested();
        var memberIds = serializer.EntityData.ToFrozenDictionary(entry => entry.Key, entry => entry.Value.Uid);
        var rawHash = ImageHash(body!);
        if (!TryCaptureHostStateDigest(document, gridId, memberIds, rawHash, out var stateHash, out code, cancellationToken, work))
            return Reject(code ?? "HostImageClockStateBudget", out issue);
        image = new(host.Frame, body!, rawHash, stateHash!, gridId, yamlIds, memberIds, initialized, nodes, characters);
        return true;
    }

    internal bool TryReadGridImage(KsProcgenHostSnapshot host, KsProcgenHostGridImage image,
        out MappingDataNode? document, out KsProcgenIssue? issue, CancellationToken cancellationToken,
        KsProcgenSourceWorkLedger? work = null)
    {
        document = null;
        if (image.Frame != host.Frame || image.CanonicalBody.Length > HostImageLimits.MaximumCharacters ||
            image.Characters != image.CanonicalBody.Length)
            return Reject("HostImageIdentityMismatch", out issue);
        if (!SpendHostImageDecode(work, image.Characters))
            return Reject("HostedImageWorkBudget", out issue);
        if (image.Sha256 != ImageHash(image.CanonicalBody))
            return Reject("HostImageIdentityMismatch", out issue);
        if (!KsProcgenPrototypeManifestSystem.TryDecodeCanonicalBody(image.CanonicalBody, HostImageLimits,
                out var node, out var code, out var nodes, cancellationToken) ||
            node is not MappingDataNode mapping || nodes != image.Nodes)
            return Reject(code ?? "HostImageInvalidNativeDocument", out issue);
        if (!KsProcgenRoomMapCaptureSystem.TryDecodeNativeGrid(mapping, image.GridYamlId, image.MemberYamlIds,
                out var terrain, out issue, cancellationToken))
            return false;
        if (!MatchesTerrain(host, terrain!, cancellationToken))
            return Reject("HostImageSerializedTerrainMismatch", out issue);
        document = mapping;
        return true;
    }

    private bool TryCaptureHostStateDigest(MappingDataNode document, int gridId, FrozenDictionary<int, EntityUid> members,
        string rawHash, out string? digest, out string? issueCode, CancellationToken cancellationToken,
        KsProcgenSourceWorkLedger? work)
    {
        digest = rawHash;
        issueCode = null;
        var clocks = new Dictionary<int, long>();
        foreach (var (row, uid) in members)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (MetaData(uid).EntityLifeStage == EntityLifeStage.MapInitialized &&
                TryComp(uid, out EmitSoundOnCollideComponent? sound))
                clocks.Add(row, sound.NextSound.Ticks);
        }
        // Retain the native fields for load. The comparison uses the absolute cooldown
        // and disregards elapsed scheduler time on the root grid.
        var normalized = false;
        foreach (var entry in (SequenceDataNode) document["entities"])
        foreach (var row in (SequenceDataNode) ((MappingDataNode) entry)["entities"])
        {
            cancellationToken.ThrowIfCancellationRequested();
            var mapping = (MappingDataNode) row;
            var id = int.Parse(((ValueDataNode) mapping["uid"]).Value, CultureInfo.InvariantCulture);
            if (!mapping.TryGet<SequenceDataNode>("components", out var components))
                continue;
            foreach (var component in components.OfType<MappingDataNode>().ToArray())
            {
                if (!component.TryGet<ValueDataNode>("type", out var type))
                    continue;
                var timeField = type.Value switch
                {
                    "EmitSoundOnCollide" when clocks.ContainsKey(id) => "nextSound",
                    "Physics" when id == gridId => "sleepTime",
                    "SpreaderGrid" when id == gridId => "updateAccumulator",
                    _ => null,
                };
                if (timeField == null || !component.Remove(timeField))
                    continue;
                normalized = true;
                if (component.Children.Count == 1)
                    components.Remove(component);
            }
            if (components.Count == 0)
                mapping.Remove("components");
        }
        if (!normalized && clocks.Count == 0)
            return true;
        if (!TryWriteHostCanonical(document, HostImageLimits, work, out var canonical, out issueCode,
                out _, out _, cancellationToken))
            return false;
        if (clocks.Count == 0)
        {
            digest = ImageHash(canonical!);
            return true;
        }
        using var buffer = new MemoryStream();
        using var output = new BinaryWriter(buffer);
        output.Write(canonical!);
        foreach (var (id, ticks) in clocks.OrderBy(entry => entry.Key))
        {
            output.Write(id);
            output.Write(ticks);
        }
        output.Flush();
        digest = Convert.ToHexString(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int) buffer.Length)));
        return true;
    }

    private static bool TryWriteHostCanonical(DataNode node, KsProcgenPrototypeManifestLimits limits,
        KsProcgenSourceWorkLedger? work, out string? body, out string? issueCode, out int nodes, out int characters,
        CancellationToken cancellationToken)
    {
        var available = work?.Remaining(KsProcgenSourceWorkKind.ImageCharacters) ?? int.MaxValue;
        if (available == 0)
        {
            body = null;
            issueCode = "HostedImageWorkBudget";
            nodes = characters = 0;
            return false;
        }

        var limited = Math.Min(available, limits.MaximumCharacters);
        var success = KsProcgenPrototypeManifestSystem.TryCanonicalBody(node, limits with { MaximumCharacters = limited },
            out body, out issueCode, out nodes, out characters, cancellationToken: cancellationToken);
        work?.ChargeExecuted(KsProcgenSourceWorkKind.ImageCharacters, characters);
        if (!success && limited < limits.MaximumCharacters && issueCode == "PrototypeManifestCharacterBudget")
            issueCode = "HostedImageWorkBudget";
        return success;
    }

    // The native canonical reader parses the text, then writes it again to check canonical form.
    private static bool SpendHostImageDecode(KsProcgenSourceWorkLedger? work, int characters) =>
        work?.Spend(KsProcgenSourceWorkKind.ImageCharacters, 2 * characters) != false;

    private static string ImageHash(string body) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)));

    private bool MatchesTerrain(KsProcgenHostSnapshot host, KsProcgenCapturedMapGrid terrain, CancellationToken cancellationToken)
    {
        if (terrain.TileSize != 1)
            return false;
        var count = 0;
        foreach (var tile in terrain.Tiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_imageTiles.TryGetDefinition(tile.PrototypeId, out var definition))
                return false;
            if (definition.TileId == 0)
                continue;
            if (!host.Terrain.TryGetValue(tile.Cell, out var expected) ||
                expected != new Tile((int) definition.TileId, flags: tile.Flags,
                    variant: tile.Variant, rotationMirroring: tile.RotationMirroring))
                return false;
            count++;
        }
        return count == host.Terrain.Count;
    }

    private void CheckGridReferences(KsProcgenHostSnapshot host, HashSet<EntityUid> members,
        CancellationToken cancellationToken, KsProcgenSourceWorkLedger? work)
    {
        // Native grid serialization can turn unresolved values into invalid IDs. Audit the
        // serialized component data first with a local reference writer that rejects them.
        var context = new HostReferenceWriter(_imageSerialization, EntityManager, members);
        var prototypes = new HashSet<string>(StringComparer.Ordinal);
        var remainingNodes = HostImageLimits.MaximumNodes;
        var remainingCharacters = HostImageLimits.MaximumCharacters;
        foreach (var uid in members.OrderBy(member => member.Id))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (MetaData(uid).EntityPrototype is { } prototype && prototypes.Add(prototype.ID))
            {
                context.WritingReadingPrototypes = true;
                foreach (var component in prototype.Components.Values)
                    CheckComponent(component.Component);
                context.WritingReadingPrototypes = false;
            }
            foreach (var component in AllComps(uid))
            {
                context.TruncatedParent = uid == host.Frame.Grid && component is TransformComponent
                    ? host.Frame.Parent : EntityUid.Invalid;
                CheckComponent(component);
            }
            context.TruncatedParent = EntityUid.Invalid;
        }
        void CheckComponent(IComponent component)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var type = component.GetType();
            if (Factory.GetRegistration(type).Unsaved)
                return;
            var nodeLimit = Math.Min(remainingNodes, work?.Remaining(KsProcgenSourceWorkKind.ReferenceReadback) ?? int.MaxValue);
            if (nodeLimit <= 0 || remainingCharacters <= 0)
                throw new KsProcgenCapturedPrototypeException("HostImageReferenceWorkBudget");
            if (work?.Remaining(KsProcgenSourceWorkKind.ImageCharacters) == 0)
                throw new KsProcgenCapturedPrototypeException("HostedImageWorkBudget");
            var value = _imageSerialization.WriteValue(type, component, alwaysWrite: true,
                context: context, notNullableOverride: true);
            var written = TryWriteHostCanonical(value, HostImageLimits with
                { MaximumNodes = nodeLimit, MaximumCharacters = remainingCharacters }, work, out _, out var failure,
                out var usedNodes, out var usedCharacters, cancellationToken);
            work?.ChargeExecuted(KsProcgenSourceWorkKind.ReferenceReadback, usedNodes);
            if (!written)
            {
                if (nodeLimit < remainingNodes && failure == "PrototypeManifestNodeBudget")
                    failure = "HostImageReferenceWorkBudget";
                throw new KsProcgenCapturedPrototypeException(failure ?? "HostImageReferenceWorkBudget");
            }
            remainingNodes -= usedNodes;
            remainingCharacters -= usedCharacters;
        }
    }

    private sealed class HostReferenceWriter : ISerializationContext, ITypeWriter<EntityUid>,
        ITypeWriter<NetEntity>, ITypeWriter<MapId>
    {
        private readonly IEntityManager _entities;
        private readonly HashSet<EntityUid> _scope;
        public SerializationManager.SerializerProvider SerializerProvider { get; }
        public bool WritingReadingPrototypes { get; set; }
        internal EntityUid TruncatedParent { get; set; } = EntityUid.Invalid;

        internal HostReferenceWriter(ISerializationManager serialization, IEntityManager entities, HashSet<EntityUid> scope)
        {
            _entities = entities;
            _scope = scope;
            SerializerProvider = new(serialization);
            SerializerProvider.RegisterSerializer(this);
        }

        public DataNode Write(ISerializationManager serializationManager, EntityUid value,
            IDependencyCollection dependencies, bool alwaysWrite = false, ISerializationContext? context = null)
        {
            if (value == EntityUid.Invalid || value == TruncatedParent)
                return new ValueDataNode("invalid");
            if (WritingReadingPrototypes || !_scope.Contains(value))
                throw new KsProcgenCapturedPrototypeException("HostImageExternalEntityReference");
            return new ValueDataNode(value.Id.ToString(CultureInfo.InvariantCulture));
        }

        public DataNode Write(ISerializationManager serializationManager, NetEntity value,
            IDependencyCollection dependencies, bool alwaysWrite = false, ISerializationContext? context = null)
        {
            if (value == NetEntity.Invalid)
                return new ValueDataNode("invalid");
            if (!_entities.TryGetEntity(value, out var uid) || uid == null)
                throw new KsProcgenCapturedPrototypeException("HostImageExternalEntityReference");
            return Write(serializationManager, uid.Value, dependencies, alwaysWrite, context);
        }

        public DataNode Write(ISerializationManager serializationManager, MapId value,
            IDependencyCollection dependencies, bool alwaysWrite = false, ISerializationContext? context = null) =>
            value == MapId.Nullspace ? new ValueDataNode("invalid") :
                throw new KsProcgenCapturedPrototypeException("HostImageExternalMapReference");
    }
}
