using Content.Shared._KS14.PopupLocalization; // KS14: deferred popup localization
using Content.Server.Atmos.Components;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.NodeGroups;
using Content.Server.NodeContainer.Nodes;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.EntitySystems;
using Content.Shared.Construction.Components;
using Content.Shared.NodeContainer;
using Content.Shared.Popups;
// Starlight Start
using Content.Shared._Starlight.Atmos.EntitySystems;
using Content.Shared._Starlight.Atmos.Components;
using Content.Server._Starlight.Plumbing.Nodes; // KS14: layer-aware plumbing nodes
// Starlight End

namespace Content.Server.Atmos.EntitySystems;

/// <summary>
/// The system responsible for checking and adjusting the connection layering of gas pipes
/// </summary>
public sealed partial class AtmosPipeLayersSystem : SharedAtmosPipeLayersSystem
{
    [Dependency] private NodeGroupSystem _nodeGroup = default!;
    [Dependency] private PipeRestrictOverlapSystem _pipeRestrictOverlap = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _xform = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<AtmosPipeLayersComponent, ComponentInit>(OnInit);
    }

    private void OnInit(Entity<AtmosPipeLayersComponent> ent, ref ComponentInit args)
    {
        SetPipeLayer(ent, ent.Comp.CurrentPipeLayer);
    }

    /// <inheritdoc/>
    public override void SetPipeLayer(Entity<AtmosPipeLayersComponent> ent, AtmosPipeLayer layer, EntityUid? user = null, EntityUid? used = null)
    {
        if (ent.Comp.PipeLayersLocked)
        {
            // KS14 start: locked plumbing variants still start with their nodes on the configured layer
            SyncNodeLayers(ent, includePipeNodes: false);
            // KS14 end
            return;
        }

        base.SetPipeLayer(ent, layer, user, used);

        // KS14 start: sync plumbing and atmos node layers with the component; replaces upstream's PipeNode-only loop below
        SyncNodeLayers(ent, includePipeNodes: true);
        // KS14 end

        if (!TryComp<NodeContainerComponent>(ent, out var nodeContainer))
            return;

        // If a user wasn't responsible for unanchoring the pipe, leave it be
        if (user == null || used == null)
            return;

        // Unanchor the pipe if its new layer overlaps with another pipe
        var xform = Transform(ent);

        if (!HasComp<PipeRestrictOverlapComponent>(ent) || !_pipeRestrictOverlap.CheckOverlap((ent, nodeContainer, xform)))
            return;

        RaiseLocalEvent(ent, new BeforeUnanchoredEvent(user.Value, used.Value));
        _xform.Unanchor(ent, xform);
        RaiseLocalEvent(ent, new UserUnanchoredEvent(user.Value, used.Value));

        _popup.PopupEntity(KsPopupMessage.Create /* KS14: localize popups on the recipient */("pipe-restrict-overlap-popup-blocked", ("pipe", ent)), ent, user.Value);
    }

    // KS14 start: update PipeNode and PlumbingNode layers associated with the entity
    private void SyncNodeLayers(Entity<AtmosPipeLayersComponent> ent, bool includePipeNodes)
    {
        if (!TryComp<NodeContainerComponent>(ent, out var nodeContainer))
            return;

        foreach (var (_, node) in nodeContainer.Nodes)
        {
            bool changed;
            switch (node)
            {
                case PipeNode pipeNode when includePipeNodes:
                    changed = pipeNode.CurrentPipeLayer != ent.Comp.CurrentPipeLayer;
                    if (changed)
                        pipeNode.CurrentPipeLayer = ent.Comp.CurrentPipeLayer;
                    break;

                case PlumbingNode plumbingNode:
                    changed = plumbingNode.CurrentPipeLayer != ent.Comp.CurrentPipeLayer;
                    if (changed)
                        plumbingNode.CurrentPipeLayer = ent.Comp.CurrentPipeLayer;
                    break;

                default:
                    continue;
            }

            if (changed && node.NodeGroup is BaseNodeGroup nodeGroup)
                _nodeGroup.QueueRemakeGroup(nodeGroup);
        }
    }
    // KS14 end
}
