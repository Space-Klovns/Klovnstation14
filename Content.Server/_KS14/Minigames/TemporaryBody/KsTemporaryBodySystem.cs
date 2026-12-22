using Content.Server._KS14.GhostRespawn;
using Content.Server.GameTicking;
using Content.Server.Ghost;
using Content.Server.Mind;
using Content.Shared.Follower;
using Content.Shared.Follower.Components;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server._KS14.Minigames.TemporaryBody;

/// <summary>
///     Lends a ghost's mind a body for a while and gives the ghost back afterwards exactly as it was: its position,
///         whether it was the mind's own entity or a visit from a body it may return to, and that body link.
/// </summary>
/// <remarks>
///     The body becomes the mind's visit in place of the ghost (<see cref="MindSystem.KsSetVisit"/>), and the ghost
///         waits in nullspace (<see cref="KsParkedGhostComponent"/>). The release undoes both. A release is either
///         asked for (<see cref="Release"/>) or forced by something outside the lender's control (see the
///         <c>Detection</c> part); either way <see cref="KsTemporaryBodyReleasedEvent"/> is raised on the body.
/// </remarks>
public sealed partial class KsTemporaryBodySystem : EntitySystem
{
    [Dependency] private MindSystem _mindSystem = default!;
    [Dependency] private GhostSystem _ghostSystem = default!;
    [Dependency] private GameTicker _gameTicker = default!;
    [Dependency] private GhostRespawnSystem _ghostRespawnSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private FollowerSystem _followerSystem = default!;
    [Dependency] private EntityQuery<MindComponent> _mindQuery = default!;
    [Dependency] private EntityQuery<KsTemporaryBodyComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<KsTemporaryBodyVisitorComponent> _visitorQuery = default!;
    [Dependency] private EntityQuery<KsParkedGhostComponent> _parkedQuery = default!;

    /// <summary>
    ///     Puts the session's mind into <paramref name="body"/>. See <see cref="Enter(Entity{MindComponent?}, EntityUid)"/>.
    /// </summary>
    public bool Enter(ICommonSession session, EntityUid body)
    {
        return _mindSystem.TryGetMind(session, out var mindUid, out var mindComponent)
            && Enter((mindUid, mindComponent), body);
    }

    /// <summary>
    ///     Puts <paramref name="mind"/>, which must be controlling a ghost, into <paramref name="body"/>, parking the
    ///         ghost. False, changing nothing, when the mind isn't in a ghost, already has a temporary body, or the
    ///         body is someone else's.
    /// </summary>
    public bool Enter(Entity<MindComponent?> mind, EntityUid body)
    {
        if (!_mindQuery.Resolve(mind.Owner, ref mind.Comp, logMissing: false)
            || _visitorQuery.HasComp(mind)
            || mind.Comp.CurrentEntity is not { } ghost
            || !HasComp<GhostComponent>(ghost)
            || !IsFreeBody(body))
            return false;

        ReleaseFollowing(ghost);

        var ghostTransform = Transform(ghost);
        EnsureComp<KsParkedGhostComponent>(ghost).SavedCoordinates = ghostTransform.Coordinates;

        var visitor = EnsureComp<KsTemporaryBodyVisitorComponent>(mind);
        visitor.Body = body;
        visitor.Ghost = ghost;
        visitor.GhostWasVisiting = mind.Comp.VisitingEntity == ghost;
        EnsureComp<KsTemporaryBodyComponent>(body).Mind = mind;

        // The parked marker is on before the session leaves the ghost, which would otherwise delete it.
        _mindSystem.KsSetVisit((mind, mind.Comp), body, attachSession: true);
        _transformSystem.DetachEntity(ghost, ghostTransform);

        _ghostRespawnSystem.RefreshGates();
        return true;
    }

    /// <summary>
    ///     Frees <paramref name="ghost"/> from whoever follows it and whoever it follows: nullspace takes children with
    ///         it, and a follower moving there is deleted.
    /// </summary>
    private void ReleaseFollowing(EntityUid ghost)
    {
        if (HasComp<FollowedComponent>(ghost))
            _followerSystem.StopAllFollowers(ghost);

        if (TryComp<FollowerComponent>(ghost, out var follower))
            _followerSystem.StopFollowingEntity(ghost, follower.Following);
    }

    private bool IsFreeBody(EntityUid body)
    {
        return !TerminatingOrDeleted(body)
            && !HasComp<VisitingMindComponent>(body)
            && !HasComp<ActorComponent>(body)
            && !_mindSystem.TryGetMind(body, out _, out _);
    }

    /// <summary>
    ///     The mind visiting <paramref name="body"/>, if it is a temporary body in use.
    /// </summary>
    public EntityUid? GetVisitor(Entity<KsTemporaryBodyComponent?> body)
    {
        return _bodyQuery.Resolve(body, ref body.Comp, logMissing: false) ? body.Comp.Mind : null;
    }

    /// <summary>
    ///     Releases <paramref name="mind"/> from its temporary body, if it has one. See <see cref="Release"/>.
    /// </summary>
    public bool ReleaseMind(EntityUid mind, KsTemporaryBodyReleaseReason reason, bool deleteBody = false)
    {
        return _visitorQuery.TryComp(mind, out var visitor) && Release(visitor.Body, reason, deleteBody);
    }

    /// <summary>
    ///     Gives the mind in <paramref name="body"/> its ghost back, as it was before <see cref="Enter(Entity{MindComponent?}, EntityUid)"/>,
    ///         and raises <see cref="KsTemporaryBodyReleasedEvent"/> on the body. False if the body has no mind to
    ///         release, so calling it twice is harmless.
    /// </summary>
    /// <param name="deleteBody">Delete the body afterwards; otherwise it stays, keeping its
    ///     <see cref="KsTemporaryBodyComponent"/>.</param>
    public bool Release(Entity<KsTemporaryBodyComponent?> body, KsTemporaryBodyReleaseReason reason, bool deleteBody)
    {
        if (!_bodyQuery.Resolve(body, ref body.Comp, logMissing: false)
            || body.Comp.Mind is not { } mindUid
            || !_visitorQuery.TryComp(mindUid, out var visitor)
            || visitor.Body != body.Owner)
            return false;

        // Cleared first: whatever this sets off (the session leaving the body, its deletion) finds it released.
        body.Comp.Mind = null;
        var ghost = visitor.Ghost;
        var ghostWasVisiting = visitor.GhostWasVisiting;

        // Unparked before the visitor goes, whose shutdown deletes a ghost still parked.
        var ghostUsable = TryUnpark(ghost);
        RemComp(mindUid, visitor);
        _mindQuery.TryComp(mindUid, out var mindComponent);
        if (mindComponent != null && !TerminatingOrDeleted(mindUid))
        {
            ReturnMind((mindUid, mindComponent), body.Owner, ghostUsable ? ghost : null, ghostWasVisiting,
                attachSession: reason != KsTemporaryBodyReleaseReason.SessionDetached);
        }

        // A ghost the mind no longer holds (something else took the mind), or whose player left, goes as upstream's
        // would: deleting a visited ghost sends the mind back to its body.
        if (ghostUsable && (reason == KsTemporaryBodyReleaseReason.SessionDetached || !Holds(mindComponent, ghost)))
            QueueDel(ghost);

        _ghostRespawnSystem.RefreshGates();

        var ev = new KsTemporaryBodyReleasedEvent(mindUid, reason);
        RaiseLocalEvent(body, ref ev);

        if (deleteBody && !TerminatingOrDeleted(body))
            QueueDel(body);

        return true;
    }

    /// <summary>
    ///     Moves the mind from <paramref name="body"/> back to the ghost, unless something else already moved it.
    /// </summary>
    private void ReturnMind(Entity<MindComponent> mind, EntityUid body, EntityUid? ghost, bool ghostWasVisiting, bool attachSession)
    {
        if (mind.Comp.VisitingEntity == body)
        {
            // A visited ghost that is gone falls back to the body it visited from, as upstream's deletion would.
            _mindSystem.KsSetVisit(mind, ghostWasVisiting ? ghost : null, attachSession);
            return;
        }

        if (mind.Comp.OwnedEntity != body)
            return;

        // The mind's own entity was deleted during the visit, so MindSystem moved the mind into this body. Upstream
        // does the same to a visited ghost and bars its return.
        if (ghost is { } ghostUid)
        {
            _mindSystem.TransferTo(mind, ghostUid, mind: mind.Comp);
            _ghostSystem.SetCanReturnToBody(new Entity<GhostComponent?>(ghostUid, null), false);
            return;
        }

        _ghostSystem.SpawnGhost(mind.AsNullable(), spawnPosition: null, canReturn: false);
    }

    private static bool Holds(MindComponent? mind, EntityUid uid)
    {
        return mind != null && (mind.OwnedEntity == uid || mind.VisitingEntity == uid);
    }

    /// <summary>
    ///     Puts a parked ghost back where it was, or at the observer spawn if that place is gone. False if the ghost
    ///         is gone or going.
    /// </summary>
    private bool TryUnpark(EntityUid ghost)
    {
        if (TerminatingOrDeleted(ghost) || EntityManager.IsQueuedForDeletion(ghost))
            return false;

        if (!_parkedQuery.TryComp(ghost, out var parked))
            return true;

        var coordinates = IsUsable(parked.SavedCoordinates)
            ? parked.SavedCoordinates
            : _gameTicker.GetObserverSpawnPoint();

        RemComp(ghost, parked);
        _transformSystem.SetCoordinates(ghost, coordinates);
        return true;
    }

    private bool IsUsable(EntityCoordinates coordinates)
    {
        return coordinates.IsValid(EntityManager)
            && !TerminatingOrDeleted(coordinates.EntityId)
            && _transformSystem.GetMap(coordinates) is { } mapUid
            && !TerminatingOrDeleted(mapUid);
    }
}
