using Content.Server._KS14.Flood.Infection;
using Content.Shared.Humanoid;

namespace Content.Server._KS14.Flood.Npc.Coordination;

public sealed partial class KsFloodCoordinationSystem
{
    private void AssignCorpse(Entity<KsFloodAssignmentComponent> entity)
    {
        EntityUid? bestUid = null;
        var bestScore = float.PositiveInfinity;
        var position = _transformSystem.GetMapCoordinates(entity.Owner);
        foreach (var targetUid in _corpses)
        {
            if (_corpseClaims.ContainsKey(targetUid))
                continue;

            var corpse = _transformSystem.GetMapCoordinates(targetUid);
            if (!position.InRange(corpse, entity.Comp.Radius) ||
                !_lineOfSightSystem.InLineOfSight(position, corpse, entity.Comp.Radius))
                continue;

            // Humanoid corpses become combat forms that can use weapons. Others still do when no human is near.
            var score = (corpse.Position - position.Position).LengthSquared() +
                        (HasComp<HumanoidProfileComponent>(targetUid) ? 0f : entity.Comp.NonHumanoidCorpsePenalty);

            // A corpse can be converted at once, while someone in critical condition must be killed first.
            if (!_mobStateSystem.IsDead(targetUid))
                score += entity.Comp.CriticalBodyPenalty;

            if (entity.Comp.Corpse == targetUid)
                score -= entity.Comp.CurrentCorpseBonus;

            if (score > bestScore || score == bestScore && bestUid is { } oldUid && targetUid.CompareTo(oldUid) >= 0)
                continue;

            bestUid = targetUid;
            bestScore = score;
        }

        if (bestUid is { } assignedUid)
            _corpseClaims[assignedUid] = entity.Owner;

        if (entity.Comp.Corpse == bestUid)
            return;

        entity.Comp.Corpse = bestUid;
        _sensorSystem.RequestReplan(entity);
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
    /// Whether a corpse, or a body in critical condition, is usable, the hive had room at the last pass for what it
    /// would become, and no other infector holds a claim on it. Before latching, ask <see cref="KsFloodConversionSystem.CanConvert"/>.
    /// </summary>
    public bool CanSeekCorpseFor(EntityUid infectorUid, EntityUid corpseUid)
    {
        if (!IsUsableBody(corpseUid))
            return false;

        // The claimant may have been given something else to do since the pass that reserved it.
        return !_corpseClaims.TryGetValue(corpseUid, out var claimantUid) || claimantUid == infectorUid ||
               !TryGetAssignedCorpse(claimantUid, out var claimedUid) || claimedUid != corpseUid ||
               !CanKeepClaim(claimantUid);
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

    private bool IsUsableBody(EntityUid uid)
        => _infectorSystem.IsAvailableBody(uid) && (_hasRoom || _conversionSystem.IsExemptFromCap(uid));

    private bool CanKeepClaim(EntityUid claimantUid)
        => !TerminatingOrDeleted(claimantUid) &&
           _formSystem.IsAutonomous(claimantUid) && _formSystem.IsLiving(claimantUid) &&
           !_formSystem.IsHeld(claimantUid) && _npcSystem.TryGetNpc(claimantUid, out _);
}
