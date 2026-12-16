using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;

namespace Content.Server._KS14.NPC.HTN.Preconditions.Fairness;

/// <summary>
///     Met while the owner reloads where it stands, in the open, as rolled when its gun last ran dry: see
///         <see cref="KsNpcOpenReloadSystem.IsOpenReloadDue"/>. Never met for an NPC without <see cref="KsNpcMistakesSettings"/>.
/// </summary>
public sealed partial class OpenReloadDuePrecondition : KsInvertiblePrecondition
{
    [Dependency] private KsNpcOpenReloadSystem _ksNpcOpenReloadSystem = default!;

    protected override bool IsMetRaw(NPCBlackboard blackboard)
    {
        return _ksNpcOpenReloadSystem.IsOpenReloadDue(blackboard.GetOwner());
    }
}
