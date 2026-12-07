using System.Linq;
using Content.Shared._KS14.Procedural;
using Robust.Shared.EntitySerialization;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenHybridStageSystem
{
    [Dependency] private IDependencyCollection _exportDependencies = default!;

    /// <summary>Serialize a retained hybrid grid for native map tools and restore captured client Sprite data.</summary>
    internal bool TryBuildDiagnosticGrid(KsProcgenHybridStage stage, out MappingDataNode? grid, out KsProcgenIssue? issue)
    {
        grid = null;
        if (!_operations.TryEnter(this)) return Reject("HybridStageOperationActive", out issue);
        try
        {
            if (InspectScene(stage, stage.MaxSpawnedEntities, stage.MaximumReferenceWork, out var members, out _, out _) is { } beforeIssue)
                return Reject(beforeIssue, out issue);
            var serializer = new EntitySerializer(_exportDependencies, new SerializationOptions
            {
                Category = FileCategory.Grid,
                MissingEntityBehaviour = MissingEntityBehaviour.Error,
            });
            serializer.SerializeEntityRecursive(stage.GridUid);
            var expected = members.ToHashSet();
            expected.Remove(stage.MapUid);
            if (serializer.GetCategory() != FileCategory.Grid || serializer.ErroringEntities.Count != 0 ||
                !expected.SetEquals(serializer.EntityData.Values.Select(entry => entry.Uid)))
                return Reject("HybridExportMemberDrift", out issue);
            var limits = stage.Extraction.Definitions.Limits;
            var capturedRooms = stage.Extraction.Rooms.ToDictionary(room => room.Room.RoomAssetId, StringComparer.Ordinal);
            foreach (var room in stage.Rooms)
            foreach (var entity in capturedRooms[room.AssetId].Entities)
            {
                var sprite = entity.ComponentOverrides.SingleOrDefault(component => component.ComponentType == "Sprite");
                var removed = entity.RemovedComponentTypes.Contains("Sprite", StringComparer.Ordinal);
                if (sprite == null && !removed) continue;
                if (!Factory.IsIgnored("Sprite") || !room.Instance.Members.TryGetValue(entity.YamlUid, out var memberUid) ||
                    !serializer.YamlUidMap.TryGetValue(memberUid, out var yamlUid) ||
                    !serializer.EntityData.TryGetValue(yamlUid, out var serialized) || serialized.Uid != memberUid)
                    return Reject("HybridExportSpriteBindingDrift", out issue);
                var row = serialized.Node;
                if (removed)
                {
                    var missing = Entries(row, "missingComponents");
                    if (!missing.OfType<ValueDataNode>().Any(entry => entry.Value == "Sprite"))
                        missing.Add(new ValueDataNode("Sprite"));
                    continue;
                }
                if (!KsProcgenPrototypeManifestSystem.TryDecodeCanonicalBody(sprite!.CanonicalBody, limits,
                        out var node, out var code) || node is not MappingDataNode componentNode ||
                    !componentNode.TryGet<ValueDataNode>("type", out var type) || type.Value != "Sprite" || KsProcgenTaggedMapping.HasTaggedKeys(componentNode))
                    return Reject(code ?? "HybridExportUnsupportedSpriteImage", out issue);
                var components = Entries(row, "components");
                if (components.OfType<MappingDataNode>().Any(entry => entry.TryGet<ValueDataNode>("type", out var name) && name.Value == "Sprite"))
                    return Reject("HybridExportDuplicateSprite", out issue);
                components.Add(componentNode);
            }
            var serializedGrid = serializer.Write();
            serializedGrid.Get<MappingDataNode>("meta").Add(KsProcgenNativeGridFormat.SpriteOverridesKey,
                new ValueDataNode(KsProcgenNativeGridFormat.SpriteOverridesVersion));
            if (InspectScene(stage, stage.MaxSpawnedEntities, stage.MaximumReferenceWork, out _, out _, out _) is { } afterIssue)
                return Reject(afterIssue, out issue);
            grid = serializedGrid;
            issue = null;
            return true;
        }
        catch (Exception exception)
        {
            Log.Debug($"Native hybrid grid serialization failed: {exception}");
            return Reject("HybridExportNativeFailure", out issue);
        }
        finally { _operations.Exit(this); }
    }

    private static SequenceDataNode Entries(MappingDataNode row, string tag)
    {
        if (row.TryGet<SequenceDataNode>(tag, out var entries)) return entries;
        entries = new();
        row.Add(tag, entries);
        return entries;
    }
}
