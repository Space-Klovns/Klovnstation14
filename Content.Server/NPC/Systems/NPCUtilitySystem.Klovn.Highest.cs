using Content.Server.NPC.Queries;

namespace Content.Server.NPC.Systems;

// The best target alone, without a result per candidate. Partial so the upstream file stays minimal.
public sealed partial class NPCUtilitySystem
{
    /// <summary>
    ///     <c>GetEntities(blackboard, proto).GetHighest()</c>, without building the results, for callers that only
    ///         want the best.
    /// </summary>
    public EntityUid KsGetHighest(NPCBlackboard blackboard, string proto)
    {
        var query = ProtoMan.Index<UtilityQueryPrototype>(proto);
        var ents = KsGather(blackboard, query);

        if (ents.Count == 0)
        {
            _entPool.Return(ents);
            return EntityUid.Invalid;
        }

        if (KsTryKeepCurrentTarget(blackboard, query, ents, out var keptTarget))
        {
            blackboard.Remove<EntityUid>(NPCBlackboard.UtilityTarget);
            _entPool.Return(ents);
            return keptTarget.GetHighest();
        }

        var count = 0;
        var highestScore = 0f;
        var bestUid = EntityUid.Invalid;
        var bestScore = 0f;

        foreach (var ent in ents)
        {
            if (count > query.Limit)
                break;

            var score = KsScore(blackboard, ent, query, bestOnly: true, highestScore);

            if (score <= 0f)
                continue;

            highestScore = MathF.Max(score, highestScore);

            // The first of equals, as MaxBy over the results picks
            if (count == 0 || score.CompareTo(bestScore) > 0)
            {
                bestUid = ent;
                bestScore = score;
            }

            count++;
        }

        blackboard.Remove<EntityUid>(NPCBlackboard.UtilityTarget);
        _entPool.Return(ents);
        return bestUid;
    }
}
