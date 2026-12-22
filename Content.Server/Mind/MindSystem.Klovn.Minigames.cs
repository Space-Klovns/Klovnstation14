using Content.Shared.Mind;
using Content.Shared.Mind.Components;

namespace Content.Server.Mind;

public sealed partial class MindSystem
{
    /// <summary>
    ///     Moves what <paramref name="mind"/> visits to <paramref name="newVisit"/> (null: nothing, so the mind is back
    ///         in its owned entity) without the side effects of <see cref="UnVisit"/> and <see cref="Visit"/>: no
    ///         <see cref="MindUnvisitedMessage"/> on the old visit, so a visited ghost isn't deleted, and no refusal
    ///         while already visiting. <see cref="MindComponent.OwnedEntity"/> is never touched.
    /// </summary>
    /// <param name="attachSession">Attach the mind's session, if connected, to what it now controls.</param>
    public void KsSetVisit(Entity<MindComponent> mind, EntityUid? newVisit, bool attachSession)
    {
        if (mind.Comp.VisitingEntity is { } oldVisit && TryComp<VisitingMindComponent>(oldVisit, out var oldVisiting))
        {
            // Nulled first, so the old visit's termination (it may be terminating now) doesn't unvisit.
            oldVisiting.MindId = null;
            if (!TerminatingOrDeleted(oldVisit))
                RemComp(oldVisit, oldVisiting);
        }

        mind.Comp.VisitingEntity = newVisit;
        if (newVisit is { } visit)
            EnsureComp<VisitingMindComponent>(visit).MindId = mind;

        Dirty(mind);

        if (attachSession && _players.TryGetSessionById(mind.Comp.UserId, out var session))
            _players.SetAttachedEntity(session, mind.Comp.CurrentEntity);
    }
}
