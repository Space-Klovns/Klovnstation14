using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Content.Shared._KS14.Procedural;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.MapRenderer._KS14.Procedural;

internal sealed class ProcgenSpriteMapInput
{
    internal readonly record struct Override(NetEntity Entity, MappingDataNode? Sprite);

    private readonly record struct SavedOverride(int YamlUid, MappingDataNode? Sprite);
    private readonly IReadOnlyList<SavedOverride> _savedOverrides;
    internal MappingDataNode Root { get; }
    internal bool HasSpriteOverrides => _savedOverrides.Count != 0;

    private ProcgenSpriteMapInput(MappingDataNode root, IReadOnlyList<SavedOverride> savedOverrides)
    {
        Root = root;
        _savedOverrides = savedOverrides;
    }

    internal static ProcgenSpriteMapInput Read(Stream stream)
    {
        using var reader = new StreamReader(stream, leaveOpen: true);
        var documents = DataNodeParser.ParseYamlStream(reader).Take(2).ToArray();
        if (documents.Length != 1 || documents[0].Root is not MappingDataNode root)
            throw new InvalidDataException("A native map file must contain one YAML mapping document.");
        var marked = root.TryGet<MappingDataNode>("meta", out var metadata) &&
            metadata.TryGet(KsProcgenNativeGridFormat.SpriteOverridesKey, out _);
        if (marked && (!metadata!.TryGet<ValueDataNode>(KsProcgenNativeGridFormat.SpriteOverridesKey, out var version) ||
                       version.Value != KsProcgenNativeGridFormat.SpriteOverridesVersion))
            throw new InvalidDataException("Unsupported procgen Sprite override version.");
        return new(root, marked ? Capture(root) : []);
    }

    internal IReadOnlyList<Override> Bind(IEntityManager entities, LoadResult result)
    {
        if (!HasSpriteOverrides) return [];
        var nativeByYaml = new Dictionary<int, NetEntity>();
        foreach (var uid in result.Entities)
        {
            if (entities.TryGetComponent(uid, out YamlUidComponent? yamlUid) &&
                !nativeByYaml.TryAdd(yamlUid.Uid, entities.GetNetEntity(uid)))
                throw new InvalidDataException("The loaded grid has duplicate native YAML entity IDs.");
        }
        var overrides = new List<Override>(_savedOverrides.Count);
        foreach (var saved in _savedOverrides)
        {
            if (!nativeByYaml.TryGetValue(saved.YamlUid, out var entity))
                throw new InvalidDataException($"Cannot bind the exported Sprite row for YAML entity {saved.YamlUid}.");
            overrides.Add(new(entity, saved.Sprite));
        }
        return overrides;
    }

    // Native loading consumes the component rows from the root mapping.
    private static IReadOnlyList<SavedOverride> Capture(MappingDataNode root)
    {
        var overrides = new List<SavedOverride>();
        foreach (var group in root.Get<SequenceDataNode>("entities").Cast<MappingDataNode>())
        foreach (var row in group.Get<SequenceDataNode>("entities").Cast<MappingDataNode>())
        {
            var sprite = row.TryGet<SequenceDataNode>("components", out var components)
                ? components.OfType<MappingDataNode>().SingleOrDefault(component =>
                    component.TryGet<ValueDataNode>("type", out var type) && type.Value == "Sprite")
                : null;
            var removed = row.TryGet<SequenceDataNode>("missingComponents", out var missing) &&
                missing.OfType<ValueDataNode>().Any(entry => entry.Value == "Sprite");
            if (sprite == null && !removed) continue;
            var id = row.Get<ValueDataNode>("uid").AsInt();
            if (sprite != null && removed)
                throw new InvalidDataException($"YAML entity {id} both overrides and removes Sprite.");
            var fields = sprite?.Copy();
            fields?.Remove("type");
            overrides.Add(new(id, fields));
        }
        return overrides;
    }
}
