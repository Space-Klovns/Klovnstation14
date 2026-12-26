using Content.Server._KS14.NPC.Squad;

namespace Content.Server._KS14.NPC.Execution;

/// <summary>
///     On a hostile whose execution was cancelled, however it came about: those who tried do not try again, and shoot it
///         like anything else that is down. Kept on the victim, so that it goes with it. See
///         <see cref="NpcExecutionSystem"/>.
/// </summary>
[RegisterComponent]
[Access(typeof(NpcExecutionSystem))]
public sealed partial class NpcExecutionRefusedComponent : Component
{
    /// <summary>
    ///     Who has given up on executing it, so that a whole squad switches together. Everyone else still tries for
    ///         themselves.
    /// </summary>
    [ViewVariables]
    public NpcSquadKnowers RefusedBy = new();
}
