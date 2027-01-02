using Content.Shared._KS14.NPC;

namespace Content.Server._KS14.NPC.Squad.Tactics.Hunt;

/// <summary>
///     Whether anyone still has a quarrel with the hunted hostile. An enemy faction's member is always one, but somebody a member
///         merely turned on for hitting it (retaliation) is only one until that wears off, and a hunt for it is over then.
/// </summary>
public sealed partial class NpcHuntSystem
{
    /// <summary>
    ///     Whether a member turned on the hunted hostile, that has worn off, and it is nobody's foe otherwise.
    /// </summary>
    /// <remarks>
    ///     Goes by aggro alone, and not by whether it is a hostile in general: a vehicle whose driver has got out belongs to nobody
    ///         either, and the squad cannot know that from where it is.
    /// </remarks>
    private bool HasLostInterest(NpcSquadGroup group, NpcHunt hunt)
    {
        if (hunt.TargetUid is not { } targetUid || !CanBeGivenUp(hunt))
            return false;

        NoteAggro(group, hunt, targetUid);

        if (hunt.AggroedUids.Count == 0)
            return false;

        foreach (var memberUid in group.GetEveryMember())
        {
            if (IsStillAfter(memberUid, targetUid, hunt))
                return false;
        }

        // The spotter as well, dead or no longer in the squad: its quarrel is the one the others took up, and ends when its own
        //      does. With it gone altogether there is no telling, and the hunt goes on as it was.
        return hunt.SpotterUid is not { } spotterUid || !TerminatingOrDeleted(spotterUid) && !IsStillAfter(spotterUid, targetUid, hunt);
    }

    /// <summary>
    ///     Adds whoever has turned on the hostile to <see cref="NpcHunt.AggroedUids"/>, where they stay once that wears off.
    /// </summary>
    private void NoteAggro(NpcSquadGroup group, NpcHunt hunt, EntityUid targetUid)
    {
        foreach (var memberUid in group.GetEveryMember())
        {
            if (_npcFactionSystem.HasAggroOn(memberUid, targetUid))
                hunt.AggroedUids.Add(memberUid);
        }
    }

    /// <summary>
    ///     Whether <paramref name="observerUid"/> has a reason of its own to go after <paramref name="targetUid"/>: it is its foe, or
    ///         shot at it without being one. Being told of it by a squadmate is not one.
    /// </summary>
    private bool IsStillAfter(EntityUid observerUid, EntityUid targetUid, NpcHunt hunt)
    {
        if (_npcFactionSystem.IsEntityHostile(observerUid, targetUid))
            return true;

        // Known by its fire. Not for one that turned on it over that: every hit starts its aggro over, so with the aggro gone the
        //      last hit is old news.
        return !hunt.AggroedUids.Contains(observerUid) &&
            _npcPerceptionSystem.TryGetContact(observerUid, targetUid, out var contact) &&
            contact.State != NpcContactState.Reported &&
            contact.RevealedUntil != default;
    }
}
