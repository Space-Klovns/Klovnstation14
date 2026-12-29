using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Robust.Shared.Collections;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Chain;

/*
    So currently chain edges *also* have chain link components
    This is intentional and it sucks
*/

/// <summary>
///     If you want to break a chain, remove <see cref="ChainLinkComponent"/>
///         from one of the links or delete it. The joints holding a chain together are <see cref="KsChainJointSystem"/>'s.
/// </summary>
public sealed partial class ChainSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private KsChainJointSystem _chainJointSystem = default!;
    [Dependency] private SharedJointSystem _jointSystem = default!;

    [Dependency] private EntityQuery<ChainLinkComponent> _linkQuery = default!;
    [Dependency] private EntityQuery<ChainEdgeComponent> _edgeQuery = default!;

    /// <returns><see cref="ChainEdgeComponent.LinkUids"/>, but without any edges.</returns>
    public ValueList<EntityUid> GetLinksWithoutEdges(Entity<ChainEdgeComponent?> firstEdgeEntity)
    {
        if (!_edgeQuery.Resolve(firstEdgeEntity, ref firstEdgeEntity.Comp))
            return [];

        var list = new ValueList<EntityUid>();
        foreach (var linkUid in firstEdgeEntity.Comp.LinkUids)
        {
            if (linkUid == firstEdgeEntity.Owner ||
                linkUid == firstEdgeEntity.Comp.OtherEdgeUid)
                continue;

            list.Add(linkUid);
        }

        return list;
    }

    /// <returns>True if this entity is linked to anything.</returns>
    public bool HasAdjacentLink(Entity<ChainLinkComponent?> linkEntity)
    {
        if (!_linkQuery.Resolve(linkEntity, ref linkEntity.Comp, logMissing: false))
            return false;

        return linkEntity.Comp.PreviousLinkUid is { } || linkEntity.Comp.NextLinkUid is { };
    }

    /// <returns>True if the chain was segmented.</returns>
    public bool TryBreakChainFrom(Entity<ChainLinkComponent?> linkEntity, bool removeJoints = true)
    {
        // A link being shut down is being broken from already (OnLinkShutdown). Breaking from it again, from an event
        //      that break raises, would take its edge off and remove the link a second time.
        if (!_linkQuery.Resolve(linkEntity, ref linkEntity.Comp, logMissing: false) ||
            linkEntity.Comp.LifeStage >= ComponentLifeStage.Stopping)
            return false;

        BreakChainFrom(linkEntity!, removeJoints: removeJoints);

        RemoveChainComponent(linkEntity, linkEntity.Comp);

        return true;
    }

    /// <returns>True if the chain was never segmented.</returns>
    public bool IsChainFullyIntact(EntityUid linkUid)
    {
        if (!_linkQuery.TryGetComponent(linkUid, out var linkComponent))
            return false;

        foreach (var edgeUid in linkComponent.EdgeUids)
        {
            var edgeComponent = _edgeQuery.GetComponent(edgeUid);
            return !edgeComponent.Broken;
        }

        return false;
    }

    [SubscribeLocalEvent]
    private void OnEdgeShutdown(Entity<ChainEdgeComponent> entity, ref ComponentShutdown args)
    {
        foreach (var linkUid in entity.Comp.LinkUids)
        {
            // The link may already be gone, when a whole chain is deleted at once (a map being deleted)
            if (_linkQuery.TryGetComponent(linkUid, out var linkComponent))
                linkComponent.EdgeUids.Remove(entity.Owner);
        }

        // Not if the link is what is being removed: an edge is taken off as its link shuts down
        if (!Terminating(entity.Owner) &&
            _linkQuery.TryGetComponent(entity.Owner, out var ownLinkComponent))
            RemoveChainComponent(entity.Owner, ownLinkComponent);

        // Now handle edges

        var broken = entity.Comp.Broken;
        if (entity.Comp.OtherEdgeUid != EntityUid.Invalid &&
            _edgeQuery.TryGetComponent(entity.Comp.OtherEdgeUid, out var otherEdgeComponent))
        {
            otherEdgeComponent.OtherEdgeUid = EntityUid.Invalid;

            if (!broken)
            {
                var otherBrokenEv = new ChainInitiallyBrokenEvent(entity, otherEdgeComponent);
                RaiseLocalEvent(entity.Comp.OtherEdgeUid, ref otherBrokenEv);

                otherEdgeComponent.Broken = true;
                Dirty(entity.Comp.OtherEdgeUid, otherEdgeComponent);
            }
        }

        if (broken)
            return;

        var ourBrokenEv = new ChainInitiallyBrokenEvent(entity, entity);
        RaiseLocalEvent(entity.Owner, ref ourBrokenEv);

        entity.Comp.Broken = true;
        Dirty(entity);
    }

    [SubscribeLocalEvent]
    private void OnLinkShutdown(Entity<ChainLinkComponent> entity, ref ComponentShutdown args)
    {
        BreakChainFrom(entity, removeJoints: true);
    }

    [SubscribeLocalEvent]
    private void OnJointRemoved(Entity<ChainLinkComponent> ourEntity, ref JointRemovedEvent args)
    {
        // A stretch joint going says nothing about the chain: it is taken off and put back as the chain changes
        if (_chainJointSystem.ForgetStretch(ourEntity, args.Joint))
            return;

        // This actually handles edges being broken

        // if its already being deleted, the chain is already broken
        if (TerminatingOrDeleted(ourEntity.Owner) ||
            ourEntity.Comp.LifeStage > ComponentLifeStage.Running) // after running is stopping
            return;

        // so, the chain has broken inbetween us and the other entity

        if (_linkQuery.TryGetComponent(args.OtherEntity, out var otherComponent))
        {
            var segmentedEv = new ChainSegmentedEvent(ourEntity);
            if (otherComponent.NextLinkUid == ourEntity.Owner) // We are the forwards link
            {
                BreakChainBackwards(ourEntity.Owner, ref segmentedEv, removeJoints: false);
                BreakChainForwards(args.OtherEntity, ref segmentedEv, removeJoints: false);
            }
            else if (otherComponent.PreviousLinkUid == ourEntity.Owner) // We are the backwards link
            {
                BreakChainBackwards(args.OtherEntity, ref segmentedEv, removeJoints: false);
                BreakChainForwards(ourEntity.Owner, ref segmentedEv, removeJoints: false);
            }
            else
            {
                // Already disconnected (both ends of a joint get this event, the first one handled it).
                //      Going on would sever links that are still connected to other neighbours.
                return;
            }

            // Update chain edges
            BreakEdges(ourEntity);

            _chainJointSystem.RefreshStretch(ourEntity.Owner);
            _chainJointSystem.RefreshStretch(args.OtherEntity);
        }
    }

    private void BreakChainFrom(Entity<ChainLinkComponent> entity, bool removeJoints = false)
    {
        var segmentedEv = new ChainSegmentedEvent(entity);
        var previousUid = entity.Comp.PreviousLinkUid;
        var nextUid = entity.Comp.NextLinkUid;

        // Segment the chain backwards
        if (entity.Comp.PreviousLinkUid is { } directlyPreviousUid)
            BreakChainForwards(directlyPreviousUid, ref segmentedEv, removeJoints: removeJoints);

        // Segment the chain forwards
        if (entity.Comp.NextLinkUid is { } directlyNextUid)
            BreakChainBackwards(directlyNextUid, ref segmentedEv, removeJoints: removeJoints);

        // Update chain edges
        if (_edgeQuery.TryGetComponent(entity.Owner, out var edgeComponent))
            RemoveChainComponent(entity.Owner, edgeComponent);

        BreakEdges(entity);

        // This link is out of the chain now, so its stretch joint, if it was an end, goes too
        _chainJointSystem.RemoveStretch(entity);

        if (previousUid is { })
            _chainJointSystem.RefreshStretch(previousUid.Value);

        if (nextUid is { })
            _chainJointSystem.RefreshStretch(nextUid.Value);
    }

    /// <summary>
    ///     Updates this link for the FORWARDS adjacent link having been broken.
    ///         Assumes the forwards link exists.
    /// </summary>
    private void BreakChainForwards(EntityUid uid, ref ChainSegmentedEvent segmentedEv, bool removeJoints = false)
    {
        // Idk why this is needed but sometimes the comp doesnt exist. Or is in the wrong lifestage GEEEEEEEEEEEEEEEEEEEEEEEEEEEEEG!
        if (!_linkQuery.TryGetComponent(uid, out var previousLinkComponent) ||
            previousLinkComponent.LifeStage > ComponentLifeStage.Stopping)
            return;

        if (removeJoints && previousLinkComponent.NextLinkJointId is { })
            _jointSystem.RemoveJoint(uid, previousLinkComponent.NextLinkJointId);

        OnAdjacentLinkBroken(uid, ref segmentedEv);

        previousLinkComponent.NextLinkUid = null;
        previousLinkComponent.NextLinkJointId = null;

        DirtyField(uid, previousLinkComponent, nameof(previousLinkComponent.NextLinkUid));

        // Incase this is an edge
        if (_edgeQuery.TryGetComponent(uid, out var edgeComponent))
            RemoveChainComponent(uid, edgeComponent);
    }

    /// <summary>
    ///     Updates this link for the BACKWARDS adjacent link having been broken.
    ///         Assumes the backwards link exists.
    /// </summary>
    private void BreakChainBackwards(EntityUid uid, ref ChainSegmentedEvent segmentedEv, bool removeJoints = false)
    {
        if (!_linkQuery.TryGetComponent(uid, out var nextLinkComponent))
            return;

        if (removeJoints && nextLinkComponent.PreviousLinkJointId is { })
            _jointSystem.RemoveJoint(uid, nextLinkComponent.PreviousLinkJointId);

        OnAdjacentLinkBroken(uid, ref segmentedEv);

        nextLinkComponent.PreviousLinkUid = null;
        nextLinkComponent.PreviousLinkJointId = null;

        DirtyField(uid, nextLinkComponent, nameof(nextLinkComponent.PreviousLinkUid));

        // Incase this is an edge #2
        if (_edgeQuery.TryGetComponent(uid, out var edgeComponent))
            RemoveChainComponent(uid, edgeComponent);
    }

    private void BreakEdges(Entity<ChainLinkComponent> entity)
    {
        foreach (var edgeUid in entity.Comp.EdgeUids.ToArray())
        {
            if (!_edgeQuery.TryGetComponent(edgeUid, out var edgeComponent)) // sometimes edge component doesnt get its shutdown called before this, so a deleted entity might not be removed from the list of edges yet
                continue;

            // first time the chain was segmented
            if (!edgeComponent.Broken)
            {
                var brokenEv = new ChainInitiallyBrokenEvent(entity, edgeComponent);
                RaiseLocalEvent(edgeUid, ref brokenEv);

                edgeComponent.Broken = true;

                Dirty(edgeUid, edgeComponent);
            }

            edgeComponent.LinkUids.Remove(entity);
        }
    }

    private void OnAdjacentLinkBroken(EntityUid uid, ref ChainSegmentedEvent ev) => RaiseLocalEvent(uid, ref ev);

    /// <summary>
    ///     Takes a link or edge off, unless it is going already. Not while the client applies a game state: the server
    ///         broke the chain the same way and took off the same components, and that state takes them off here.
    /// </summary>
    private void RemoveChainComponent(EntityUid uid, IComponent component)
    {
        if (component.LifeStage >= ComponentLifeStage.Stopping || _gameTiming.ApplyingState)
            return;

        RemComp(uid, component);
    }

    /// <summary>
    ///     The link <paramref name="uid"/> is, unless it is being taken out of its chain.
    /// </summary>
    public bool TryGetLiveLink(EntityUid uid, [NotNullWhen(true)] out ChainLinkComponent? linkComponent)
    {
        return _linkQuery.TryGetComponent(uid, out linkComponent) &&
            linkComponent.LifeStage <= ComponentLifeStage.Running;
    }

    /// <summary>
    ///     Throws if the chains length isn't at least 1.
    /// </summary>
    /// <returns>List of chain entities spawned.</returns>
    public List<EntityUid> SpawnChain(
        EntProtoId entProtoId,
        EntityCoordinates coordinates,
        int length,
        float yOffset,
        out EntityUid startUid,
        out EntityUid endUid
    )
    {
        if (length < 1)
            throw new ArgumentOutOfRangeException(nameof(length), "Chain must have at least one link!");

        startUid = EntityUid.Invalid;
        endUid = EntityUid.Invalid;

        // Currently client is just NO JUST NO
        if (_netManager.IsClient)
            return [];

        var offset = new Vector2(0f, yOffset);
        var lastEntity = SpawnLink(entProtoId, coordinates);
        var entities = new List<EntityUid> { lastEntity.Owner };

        for (var i = 1; i < length; i++)
        {
            var linkEntity = SpawnLink(entProtoId, coordinates);
            entities.Add(linkEntity.Owner);

            LinkTogether(lastEntity, linkEntity, _chainJointSystem.Connect(lastEntity, linkEntity, offset));
            lastEntity = linkEntity;
        }

        startUid = entities[0];
        endUid = lastEntity.Owner;
        SetEdges(startUid, endUid, entities);
        return entities;
    }

    /// <summary>
    ///     This time the start and end chain entities already exist.
    /// </summary>
    /// <returns>List of chain entities spawned, and the entities that were provided.</returns>
    public List<EntityUid> SpawnChainInbetween(
        EntProtoId entProtoId,
        EntityCoordinates coordinates,
        int inbetweenLength,
        float yOffset,
        EntityUid startUid,
        EntityUid endUid
    )
    {
        // Currently client is just NO JUST NO
        if (_netManager.IsClient)
            return [];

        var offset = new Vector2(0f, yOffset);
        Entity<ChainLinkComponent> startEntity = (startUid, AddComp<ChainLinkComponent>(startUid));
        var lastEntity = startEntity;
        var entities = new List<EntityUid> { startUid, endUid };

        for (var i = 0; i < inbetweenLength; i++)
        {
            var linkEntity = SpawnLink(entProtoId, coordinates);
            entities.Add(linkEntity.Owner);

            // The start was already there, and the first link is spawned just now. Between two new links it does not matter.
            var jointId = lastEntity.Owner == startUid
                ? _chainJointSystem.ConnectNextTick(lastEntity, linkEntity, offset)
                : _chainJointSystem.Connect(lastEntity, linkEntity, offset);
            LinkTogether(lastEntity, linkEntity, jointId);
            lastEntity = linkEntity;
        }

        // finally, link the last link to the end, which was already there as well
        Entity<ChainLinkComponent> endEntity = (endUid, AddComp<ChainLinkComponent>(endUid));
        LinkTogether(lastEntity, endEntity, _chainJointSystem.ConnectNextTick(lastEntity, endEntity, offset));

        SetEdges(startUid, endUid, entities);
        return entities;
    }

    private Entity<ChainLinkComponent> SpawnLink(EntProtoId entProtoId, EntityCoordinates coordinates)
    {
        var linkUid = PredictedSpawnAtPosition(entProtoId, coordinates);
        return (linkUid, AddComp<ChainLinkComponent>(linkUid));
    }

    /// <summary>
    ///     Makes two links neighbours, held together by the joint <paramref name="jointId"/>: basically a linked list.
    /// </summary>
    private static void LinkTogether(Entity<ChainLinkComponent> previousEntity, Entity<ChainLinkComponent> nextEntity, string jointId)
    {
        nextEntity.Comp.PreviousLinkUid = previousEntity.Owner;
        previousEntity.Comp.NextLinkUid = nextEntity.Owner;

        previousEntity.Comp.NextLinkJointId = jointId;
        nextEntity.Comp.PreviousLinkJointId = jointId;
    }

    /// <summary>
    ///     Finishes a chain whose links are all linked: its two ends become its edges.
    /// </summary>
    /// <param name="linkUids">Every link in it, both ends included.</param>
    private void SetEdges(EntityUid startUid, EntityUid endUid, List<EntityUid> linkUids)
    {
        var startEdgeComponent = AddComp<ChainEdgeComponent>(startUid);
        startEdgeComponent.LinkUids = [.. linkUids]; // clone the list
        startEdgeComponent.OtherEdgeUid = endUid;

        var endEdgeComponent = AddComp<ChainEdgeComponent>(endUid);
        endEdgeComponent.LinkUids = [.. linkUids]; // clone the list.. again
        endEdgeComponent.OtherEdgeUid = startUid;

        // Every link answers to both edges, or breaking the chain would only ever break the start edge
        foreach (var linkUid in linkUids)
        {
            var edgeUids = _linkQuery.GetComponent(linkUid).EdgeUids;
            edgeUids.Add(startUid);
            edgeUids.Add(endUid);
        }

        _chainJointSystem.RefreshStretch(startUid);
    }

    /// <summary>
    ///     Does nothing if the start/end entities are already linked.
    /// </summary>
    /// <returns>Whether the chain was spawned or not.</returns>
    public bool TrySpawnChainInbetween(
        EntProtoId entProtoId,
        EntityCoordinates coordinates,
        int inbetweenLength,
        float yOffset,
        EntityUid startUid,
        EntityUid endUid,
        [NotNullWhen(true)] out List<EntityUid>? entities
    )
    {
        if (_linkQuery.HasComponent(startUid) ||
            _linkQuery.HasComponent(endUid))
        {
            entities = null;
            return false;
        }

        entities = SpawnChainInbetween(
            entProtoId,
            coordinates,
            inbetweenLength,
            yOffset,
            startUid,
            endUid
        );
        return true;
    }
}
