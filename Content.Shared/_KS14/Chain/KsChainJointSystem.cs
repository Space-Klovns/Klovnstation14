using System.Numerics;
using Robust.Shared.Containers;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Dynamics.Joints;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Chain;

/// <summary>
///     The physics joints that hold a chain (<see cref="ChainSystem"/>) together: one between each two neighbouring links,
///         and one from end to end of a segment, which keeps it from stretching.
/// </summary>
public sealed partial class KsChainJointSystem : EntitySystem
{
    [Dependency] private ChainSystem _chainSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedJointSystem _jointSystem = default!;

    [Dependency] private EntityQuery<JointComponent> _jointQuery = default!;

    private const string StretchJointSuffix = "chainstretch";

    /// <summary>
    ///     Most links walked looking for a segment's ends, against a chain that somehow loops.
    /// </summary>
    private const int MaxStretchWalk = 1000;

    /// <summary>
    ///     Link joints to make a tick from now, by <see cref="ConnectNextTick"/>.
    /// </summary>
    private readonly List<PendingLinkJoint> _pendingLinkJoints = new();

    private readonly record struct PendingLinkJoint(EntityUid FirstUid, EntityUid SecondUid, Vector2 Offset, string Id, GameTick After);

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_pendingLinkJoints.Count == 0)
            return;

        var tick = _gameTiming.CurTick;

        for (var i = _pendingLinkJoints.Count - 1; i >= 0; i--)
        {
            var pending = _pendingLinkJoints[i];
            if (tick <= pending.After)
                continue;

            _pendingLinkJoints.RemoveAt(i);

            // Still linked as it was: not broken, or deleted, in the meantime.
            if (TerminatingOrDeleted(pending.FirstUid) ||
                TerminatingOrDeleted(pending.SecondUid) ||
                !_chainSystem.TryGetLiveLink(pending.FirstUid, out var firstComponent) ||
                firstComponent.NextLinkUid != pending.SecondUid ||
                firstComponent.NextLinkJointId != pending.Id)
                continue;

            CreateLinkJoint(pending.FirstUid, pending.SecondUid, pending.Offset, pending.Id);

            // The stretch joint goes by the link joints, and could not be made without this one.
            RefreshStretch(pending.FirstUid);
        }
    }

    /// <summary>
    ///     Joins two links now.
    /// </summary>
    /// <returns>The joint's id.</returns>
    public string Connect(EntityUid firstUid, EntityUid secondUid, Vector2 offset)
    {
        var jointId = GetLinkJointId(firstUid);
        CreateLinkJoint(firstUid, secondUid, offset, jointId);
        return jointId;
    }

    /// <summary>
    ///     Joins two links next tick, if they are still neighbours by that joint then: a link that was already there, to one
    ///         just spawned. Made in the same tick, the client gets the joint before the new link has a place in the world,
    ///         skips it on the old link, and logs "the joint already existed" once the new one starts up with it.
    /// </summary>
    /// <returns>The id the joint will have.</returns>
    public string ConnectNextTick(EntityUid firstUid, EntityUid secondUid, Vector2 offset)
    {
        var jointId = GetLinkJointId(firstUid);
        _pendingLinkJoints.Add(new PendingLinkJoint(firstUid, secondUid, offset, jointId, _gameTiming.CurTick));
        return jointId;
    }

    private void CreateLinkJoint(EntityUid firstUid, EntityUid secondUid, Vector2 offset, string id)
    {
        var joint = _jointSystem.CreateDistanceJoint(firstUid, secondUid, anchorA: offset, anchorB: -offset, id: id);

        joint.CollideConnected = false;
        joint.MinLength = offset.Y * 0.95f;
        joint.Length = joint.MinLength;
        joint.MaxLength = offset.Y;
    }

    private string GetLinkJointId(EntityUid firstUid)
    {
        return _gameTiming.CurTick.ToString() + firstUid.ToString() + "chain";
    }

    // Containers relay a contained body's joints to the container's owner, so a stretch joint between two ends in the
    //      same container (both held by one person) would join that owner to itself, which crashes the physics solver.
    //      Stretch joints therefore only exist while neither end is contained.
    [SubscribeLocalEvent]
    private void OnLinkInserted(Entity<ChainLinkComponent> entity, ref EntGotInsertedIntoContainerMessage args)
        => RefreshStretch(entity.Owner);

    [SubscribeLocalEvent]
    private void OnLinkRemoved(Entity<ChainLinkComponent> entity, ref EntGotRemovedFromContainerMessage args)
        => RefreshStretch(entity.Owner);

    /// <summary>
    ///     Forgets <paramref name="joint"/>, which has just been removed from <paramref name="entity"/>, if it is a
    ///         stretch joint.
    /// </summary>
    /// <returns>Whether it is one, <paramref name="entity"/>'s current one or not.</returns>
    public bool ForgetStretch(Entity<ChainLinkComponent> entity, Joint joint)
    {
        if (!joint.ID.EndsWith(StretchJointSuffix))
            return false;

        if (entity.Comp.StretchJointId == joint.ID)
            entity.Comp.StretchJointId = null;

        return true;
    }

    /// <summary>
    ///     Puts the stretch joint of the segment <paramref name="linkUid"/> is in where it should be: between the
    ///         segment's two ends if it has at least three links and neither end is in a container, and nowhere otherwise.
    ///         Takes any stretch joint the ends had off first, since a break changes which links are the ends.
    /// </summary>
    /// <remarks>
    ///     A stretch joint keeps a long chain from stretching apart link by link, which is jank: each link joint only
    ///         holds its own two links together.
    /// </remarks>
    public void RefreshStretch(EntityUid linkUid)
    {
        // Joints are networked: the server's are the only ones
        if (_netManager.IsClient ||
            !_chainSystem.TryGetLiveLink(linkUid, out var linkComponent))
            return;

        var start = (Uid: linkUid, Comp: linkComponent);
        var end = start;
        var count = 1;

        while (start.Comp.PreviousLinkUid is { } previousUid && _chainSystem.TryGetLiveLink(previousUid, out var previousComponent) && count <= MaxStretchWalk)
        {
            start = (previousUid, previousComponent);
            count++;
        }

        while (end.Comp.NextLinkUid is { } nextUid && _chainSystem.TryGetLiveLink(nextUid, out var nextComponent) && count <= MaxStretchWalk)
        {
            end = (nextUid, nextComponent);
            count++;
        }

        RemoveStretch((start.Uid, start.Comp));
        RemoveStretch((end.Uid, end.Comp));

        // Two links are held together by their own joint already
        if (count < 3 ||
            TerminatingOrDeleted(start.Uid) ||
            TerminatingOrDeleted(end.Uid) ||
            _containerSystem.IsEntityInContainer(start.Uid) ||
            _containerSystem.IsEntityInContainer(end.Uid))
            return;

        // The links' own joint gives the chain's measurements
        if (start.Comp.NextLinkJointId is not { } linkJointId ||
            !_jointQuery.TryGetComponent(start.Uid, out var jointComponent) ||
            !jointComponent.GetJoints.TryGetValue(linkJointId, out var linkJoint) ||
            linkJoint is not DistanceJoint linkDistanceJoint)
            return;

        // As long as the chain can get when pulled straight: every link joint at its longest, and every link in between
        //      spanning the distance between its two anchors. Never shorter, so it never fights the link joints.
        var linkSpan = (linkDistanceJoint.LocalAnchorA - linkDistanceJoint.LocalAnchorB).Length();
        var maxLength = (count - 1) * linkDistanceJoint.MaxLength + (count - 2) * linkSpan;

        var stretchJoint = _jointSystem.CreateDistanceJoint(
            start.Uid,
            end.Uid,
            anchorA: linkDistanceJoint.LocalAnchorA,
            anchorB: linkDistanceJoint.LocalAnchorB,
            id: _gameTiming.CurTick.ToString() + start.Uid.ToString() + StretchJointSuffix);

        stretchJoint.CollideConnected = false;
        stretchJoint.MinLength = 0f;
        stretchJoint.MaxLength = maxLength;
        stretchJoint.Length = maxLength;

        start.Comp.StretchJointId = stretchJoint.ID;
        end.Comp.StretchJointId = stretchJoint.ID;
    }

    /// <summary>
    ///     Takes off the stretch joint <paramref name="entity"/> has as an end of its segment, if it has one.
    /// </summary>
    public void RemoveStretch(Entity<ChainLinkComponent> entity)
    {
        if (entity.Comp.StretchJointId is not { } stretchJointId)
            return;

        // The other end's id is cleared by ForgetStretch
        entity.Comp.StretchJointId = null;
        _jointSystem.RemoveJoint(entity.Owner, stretchJointId);
    }
}
