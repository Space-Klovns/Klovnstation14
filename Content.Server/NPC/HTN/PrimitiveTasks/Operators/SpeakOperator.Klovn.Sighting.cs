using Content.Server._KS14.NPC.Perception;

namespace Content.Server.NPC.HTN.PrimitiveTasks.Operators;

public sealed partial class SpeakOperator
{
    [Dependency] private NpcPerceptionSystem _npcPerceptionSystem = default!;

    /// <summary>
    ///     Blackboard key of the hostile the line is about. With one set, and <see cref="CooldownID"/>, the line is said once
    ///         per sighting (<see cref="NpcContact.FirstSeen"/>) rather than every time the task comes round after the
    ///         cooldown: not if the last one was said since this hostile came into sight. One in sight all along, across a
    ///         counter neither can cross, say, was called out again every few seconds. The task succeeds either way.
    /// </summary>
    [DataField]
    public string KsSightingKey = string.Empty;

    private string KsSaidAtKey => $"{CooldownID}SaidAt";

    /// <summary>
    ///     Whether the line was already said for the sighting <see cref="KsSightingKey"/> is about. Never for an NPC that
    ///         has no contact with it.
    /// </summary>
    private bool KsWasSaidThisSighting(NPCBlackboard blackboard)
    {
        return KsSightingKey != string.Empty &&
            CooldownID != string.Empty &&
            blackboard.TryGetValue<TimeSpan>(KsSaidAtKey, out var saidAt, _entMan) &&
            blackboard.TryGetValue<EntityUid>(KsSightingKey, out var targetUid, _entMan) &&
            _npcPerceptionSystem.TryGetContact(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), targetUid, out var contact) &&
            contact.FirstSeen <= saidAt;
    }

    private void KsNoteSaid(NPCBlackboard blackboard)
    {
        if (KsSightingKey != string.Empty && CooldownID != string.Empty)
            blackboard.SetValue(KsSaidAtKey, _gameTiming.CurTime);
    }
}
