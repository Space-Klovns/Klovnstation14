using Content.Shared._Starlight.Atmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Shared._KS14.Atmos.Piping;

/// <summary>
///     The direction, layer and kind of one pipe node, as an entity prototype declares it.
/// </summary>
public readonly record struct KsPipeNodeData(PipeDirection Direction, AtmosPipeLayer Layer, PipeNodeKind Kind);

/// <summary>
///     Reads the pipe nodes an entity prototype declares, on both client and server.
/// </summary>
/// <remarks>
///     <c>NodeContainerComponent.Nodes</c> is server-only, so the client has no nodes to look at.
///     Placement previews (the RPD and RPLD ghosts) still need to know where a pipe's ends are to
///     predict overlap, so this reads them from the prototype's resolved YAML instead.
///     Every node with a <c>pipeDirection</c> is a pipe node (<c>PipeNode</c> and its subclasses, and <c>PlumbingNode</c>).
/// </remarks>
public sealed partial class KsPipeNodePrototypeSystem : EntitySystem
{
    private const string PlumbingNodeTag = "!type:PlumbingNode";

    private readonly Dictionary<string, KsPipeNodeData[]> _cache = new();

    [SubscribeLocalEvent]
    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<EntityPrototype>())
            _cache.Clear();
    }

    /// <summary>
    ///     The pipe nodes the prototype declares, unrotated. Empty if it has none.
    /// </summary>
    public IReadOnlyList<KsPipeNodeData> GetPrototypeNodes(string prototypeId)
    {
        if (_cache.TryGetValue(prototypeId, out var cached))
            return cached;

        var nodes = ReadNodes(prototypeId);
        _cache[prototypeId] = nodes;
        return nodes;
    }

    /// <summary>
    ///     The pipe nodes of an existing entity, rotated by its local rotation, with the layers the server gives them.
    /// </summary>
    public IEnumerable<KsPipeNodeData> GetEntityNodes(EntityUid uid, TransformComponent transformComponent)
    {
        if (MetaData(uid).EntityPrototype is not { } prototype)
            yield break;

        TryComp<AtmosPipeLayersComponent>(uid, out var layersComponent);

        foreach (var node in GetPrototypeNodes(prototype.ID))
        {
            // Mirrors AtmosPipeLayersSystem.SyncNodeLayers: plumbing nodes always follow the component,
            // atmos nodes follow it unless the layer is locked.
            var layer = node.Layer;
            if (layersComponent != null && (node.Kind == PipeNodeKind.Plumbing || !layersComponent.PipeLayersLocked))
                layer = layersComponent.CurrentPipeLayer;

            yield return node with
            {
                Direction = node.Direction.RotatePipeDirection(transformComponent.LocalRotation),
                Layer = layer,
            };
        }
    }

    private KsPipeNodeData[] ReadNodes(string prototypeId)
    {
        if (!ProtoMan.TryGetMapping<EntityPrototype>(prototypeId, out var mapping)
            || !mapping.TryGet<SequenceDataNode>("components", out var components))
        {
            return [];
        }

        var result = new List<KsPipeNodeData>();
        foreach (var componentNode in components.Sequence)
        {
            if (componentNode is not MappingDataNode componentMapping
                || !componentMapping.TryGet<ValueDataNode>("type", out var typeNode)
                || typeNode.Value != "NodeContainer"
                || !componentMapping.TryGet<MappingDataNode>("nodes", out var nodesMapping))
            {
                continue;
            }

            foreach (var (_, node) in nodesMapping.Children)
            {
                if (node is not MappingDataNode nodeMapping
                    || !nodeMapping.TryGet<ValueDataNode>("pipeDirection", out var directionNode)
                    || !Enum.TryParse<PipeDirection>(directionNode.Value, out var direction))
                {
                    continue;
                }

                var layer = AtmosPipeLayer.Primary;
                if (nodeMapping.TryGet<ValueDataNode>("pipeLayer", out var layerNode)
                    && Enum.TryParse<AtmosPipeLayer>(layerNode.Value, out var parsedLayer))
                {
                    layer = parsedLayer;
                }

                var kind = nodeMapping.Tag == PlumbingNodeTag ? PipeNodeKind.Plumbing : PipeNodeKind.Atmospherics;
                result.Add(new KsPipeNodeData(direction, layer, kind));
            }
        }

        return result.ToArray();
    }
}
