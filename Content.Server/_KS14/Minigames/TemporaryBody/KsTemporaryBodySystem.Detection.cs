using Content.Server._KS14.GhostRespawn;
using Content.Server.Ghost;
using Content.Server.Mind;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Robust.Shared.Player;

namespace Content.Server._KS14.Minigames.TemporaryBody;

// Releases forced by things outside the lender's control, and keeping a visitor from respawning.
public sealed partial class KsTemporaryBodySystem
{
    private static readonly LocId RespawnDeniedReason = "ks-temporary-body-respawn-denied";

    // Before MindSystem, whose OnVisitingTerminating would unvisit to the mind's owned entity (a parked ghost or a
    // body it left), and whose OnMindContainerTerminating would ghost a mind that fell into this body.
    [SubscribeLocalEvent(before: [typeof(MindSystem)])]
    private void OnBodyTerminating(Entity<KsTemporaryBodyComponent> entity, ref EntityTerminatingEvent args)
    {
        Release(entity.AsNullable(), KsTemporaryBodyReleaseReason.BodyDeleted, deleteBody: false);
    }

    // We never raise it ourselves (KsSetVisit doesn't), so any arrival is something else unvisiting the mind.
    // By-value class event: no Entity<T> handler (RA0054).
    [SubscribeLocalEvent]
    private void OnBodyUnvisited(EntityUid uid, KsTemporaryBodyComponent component, MindUnvisitedMessage args)
    {
        Release((uid, component), KsTemporaryBodyReleaseReason.MindMovedAway, deleteBody: false);
    }

    // Our own releases clear the body's mind before the session leaves, so this is a disconnect or a foreign attach.
    // By-value class event: no Entity<T> handler (RA0054).
    [SubscribeLocalEvent]
    private void OnBodyPlayerDetached(EntityUid uid, KsTemporaryBodyComponent component, PlayerDetachedEvent args)
    {
        Release((uid, component), KsTemporaryBodyReleaseReason.SessionDetached, deleteBody: false);
    }

    // Ghosting from a temporary body goes back to the parked ghost instead of making a new one.
    [SubscribeLocalEvent]
    private void OnGhostAttempt(GhostAttemptHandleEvent args)
    {
        if (args.Handled)
            return;

        EntityUid? mindUid = null;
        var query = EntityQueryEnumerator<KsTemporaryBodyVisitorComponent, MindComponent>();
        while (query.MoveNext(out var uid, out _, out var mindComponent))
        {
            if (mindComponent != args.Mind)
                continue;

            mindUid = uid;
            break;
        }

        // Released outside the loop: it removes the visitor component being enumerated.
        if (mindUid == null || !ReleaseMind(mindUid.Value, KsTemporaryBodyReleaseReason.GhostAttempt))
            return;

        args.Handled = true;
        args.Result = true;
    }

    // The mind is gone (an admin erase) with its visit: nobody is left to unpark the ghost, so it goes, and the body
    // forgets the mind and tells whoever lent it. A release removes the component after unparking and clearing the
    // body's mind, so it finds nothing to do.
    [SubscribeLocalEvent]
    private void OnVisitorShutdown(Entity<KsTemporaryBodyVisitorComponent> entity, ref ComponentShutdown args)
    {
        if (_parkedQuery.HasComp(entity.Comp.Ghost) && !TerminatingOrDeleted(entity.Comp.Ghost))
            QueueDel(entity.Comp.Ghost);

        if (!_bodyQuery.TryComp(entity.Comp.Body, out var body) || body.Mind != entity.Owner)
            return;

        body.Mind = null;
        var ev = new KsTemporaryBodyReleasedEvent(entity.Owner, KsTemporaryBodyReleaseReason.MindDeleted);
        RaiseLocalEvent(entity.Comp.Body, ref ev);
    }

    // A respawn would take the player out of the body mid-game (the act message is the client's word alone).
    [SubscribeLocalEvent]
    private void OnCanGhostRespawn(ref KsCanGhostRespawnEvent args)
    {
        if (_mindSystem.TryGetMind(args.Session, out var mindUid, out _) && _visitorQuery.HasComp(mindUid))
            args.Deny(RespawnDeniedReason);
    }
}
