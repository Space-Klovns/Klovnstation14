using Content.Server.NPC;
using Content.Shared.Humanoid;

namespace Content.Server._KS14.Flood.Npc;

public sealed partial class KsFloodCoordinationSystem
{
    private void AssignCorpse(Entity<KsFloodAssignmentComponent> entity, NPCBlackboard board)
    {
        EntityUid? bestUid = null;
        var bestScore = float.PositiveInfinity;
        var origin = Transform(entity).Coordinates;
        var position = _transformSystem.ToMapCoordinates(origin);
        foreach (var targetUid in _entityLookupSystem.GetEntitiesInRange(origin, entity.Comp.Radius))
        {
            if (!_infectorSystem.IsAvailableCorpse(targetUid) || _claimedCorpses.Contains(targetUid))
                continue;

            var corpse = _transformSystem.GetMapCoordinates(targetUid);
            if (!_lineOfSightSystem.InLineOfSight(position, corpse, entity.Comp.Radius))
                continue;

            // Humanoid corpses become combat forms that can use weapons. Others still do when no human is near.
            var score = (corpse.Position - position.Position).LengthSquared() +
                        (HasComp<HumanoidProfileComponent>(targetUid) ? 0f : entity.Comp.NonHumanoidCorpsePenalty);
            if (entity.Comp.Corpse == targetUid)
                score -= entity.Comp.CurrentCorpseBonus;

            if (score > bestScore || score == bestScore && bestUid is { } oldUid && targetUid.CompareTo(oldUid) >= 0)
                continue;

            bestUid = targetUid;
            bestScore = score;
        }

        if (bestUid is { } assignedUid)
            _claimedCorpses.Add(assignedUid);

        entity.Comp.Corpse = bestUid;
        SetKey(entity, board, CorpseClaimKey, bestUid);
    }

    /// <summary>
    /// Finds the corpse an infector has reserved. It may no longer be usable.
    /// </summary>
    public bool TryGetAssignedCorpse(EntityUid infectorUid, out EntityUid corpseUid)
    {
        corpseUid = default;
        if (!_npcSystem.TryGetNpc(infectorUid, out _) ||
            !TryComp<KsFloodAssignmentComponent>(infectorUid, out var assignmentComponent) ||
            assignmentComponent.Corpse is not { } assignedUid)
            return false;

        corpseUid = assignedUid;
        return true;
    }

    /// <summary>
    /// Whether a corpse is usable and no other infector holds a claim on it.
    /// </summary>
    public bool CanSeekCorpseFor(EntityUid infectorUid, EntityUid corpseUid)
    {
        if (!_infectorSystem.IsAvailableCorpse(corpseUid))
            return false;

        var query = EntityQueryEnumerator<KsFloodAssignmentComponent>();
        while (query.MoveNext(out var claimantUid, out var assignmentComponent))
        {
            if (claimantUid != infectorUid && assignmentComponent.Corpse == corpseUid && CanKeepClaim(claimantUid))
                return false;
        }

        return true;
    }

    /// <summary>
    /// <see cref="CanSeekCorpseFor"/>, but also false while the infector has a usable corpse of its own elsewhere.
    /// </summary>
    public bool CanPursueCorpse(EntityUid infectorUid, EntityUid corpseUid)
    {
        if (!CanSeekCorpseFor(infectorUid, corpseUid))
            return false;

        return !TryGetAssignedCorpse(infectorUid, out var assignedUid) ||
               assignedUid == corpseUid || !CanSeekCorpseFor(infectorUid, assignedUid);
    }

    private bool CanKeepClaim(EntityUid claimantUid)
        => !TerminatingOrDeleted(claimantUid) && !EntityManager.IsQueuedForDeletion(claimantUid) &&
           _floodSystem.IsAutonomous(claimantUid) && _mobStateSystem.IsAlive(claimantUid) &&
           !_buckleSystem.IsBuckled(claimantUid) && _npcSystem.TryGetNpc(claimantUid, out _);
}
