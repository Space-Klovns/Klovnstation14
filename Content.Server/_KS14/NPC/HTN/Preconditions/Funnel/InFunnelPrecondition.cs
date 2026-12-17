using Content.Server._KS14.NPC.Funnel;
using Content.Server.NPC;

namespace Content.Server._KS14.NPC.HTN.Preconditions.Funnel;

/// <summary>
///     Met while the owner has been in a funnel against what is at <see cref="TargetKey"/> for long enough to move on (see
///         <see cref="NpcFunnelSystem"/>), as <see cref="Mode"/> narrows it.
/// </summary>
public sealed partial class InFunnelPrecondition : KsInvertiblePrecondition
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private NpcFunnelSystem _npcFunnelSystem = default!;

    [DataField]
    public string TargetKey = "Target";

    [DataField]
    public InFunnelMode Mode = InFunnelMode.Any;

    protected override bool IsMetRaw(NPCBlackboard blackboard)
    {
        if (Mode == InFunnelMode.Aware)
            return _entityManager.HasComponent<NpcFunnelComponent>(blackboard.GetOwner());

        if (!blackboard.TryGetValue<EntityUid>(TargetKey, out var targetUid, _entityManager) ||
            !_npcFunnelSystem.HasSettledInFunnel(blackboard.GetOwner(), targetUid))
            return false;

        return Mode switch
        {
            InFunnelMode.Push => _npcFunnelSystem.IsPushContext(targetUid),
            InFunnelMode.Retreat => !_npcFunnelSystem.IsPushContext(targetUid),
            _ => true,
        };
    }
}

/// <summary>
///     What <see cref="InFunnelPrecondition"/> asks.
/// </summary>
public enum InFunnelMode : byte
{
    /// <summary>In a funnel for long enough.</summary>
    Any,
    /// <summary>As Any, and the hostile is reloading or kept down.</summary>
    Push,
    /// <summary>As Any, and the hostile is neither.</summary>
    Retreat,
    /// <summary>Only that the owner knows funnels at all: a cheap gate for a branch that finds its target after the preconditions.</summary>
    Aware,
}
