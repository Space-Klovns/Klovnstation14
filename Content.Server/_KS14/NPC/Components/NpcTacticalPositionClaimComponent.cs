using Robust.Shared.Analyzers;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Components;

/// <summary>
///     Marks an NPC as having reserved a dynamically-picked tactical position (camping/retreat/advance
///     destination), so other NPCs querying TacticalPositionOperator avoid/discourage nearby candidates.
///     Added/refreshed by NpcTacticalPositionClaimSystem.Claim and removed on release. One that no longer
///     holds is ignored wherever claims are read, rather than removed by a sweep.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class NpcTacticalPositionClaimComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityCoordinates Coordinates;

    /// <summary>
    ///     When it lapses, unless the plan it was made for is still running.
    /// </summary>
    [AutoPausedField]
    [ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan ExpiresAt;

    [ViewVariables(VVAccess.ReadOnly)]
    public float ClearanceRadius;

    /// <summary>
    ///     What made the claim, so that only it ends it: an operator, for a plan's; null for the squad's cover plan.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public object? Source;

    /// <summary>
    ///     Whether the plan it was made for is over: it then holds only while the owner is still walking to it.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public bool OnlyWhileWalking;
}
