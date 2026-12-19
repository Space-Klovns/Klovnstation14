using System.Numerics;
using Content.Server.NPC.Systems;

namespace Content.Server.NPC.Components;

/// <summary>
///     Where beside a vehicle's hull a melee NPC goes to hit it (<c>NPCCombatSystem.Klovn.ShapedTargets.cs</c>): its middle
///         is under the hull, where no path ends.
/// </summary>
public sealed partial class NPCMeleeCombatComponent
{
    /// <summary>
    ///     The vehicle <see cref="KsApproachOffset"/> is beside, or <see cref="EntityUid.Invalid"/> for none.
    /// </summary>
    [ViewVariables, Access(typeof(NPCCombatSystem))]
    public EntityUid KsApproachTarget;

    /// <summary>
    ///     The spot steered to beside <see cref="KsApproachTarget"/>, in its own frame, kept while it stays free, so that the
    ///         path to it is not asked for again as the NPC walks; null if none was free, when it steers to the middle.
    /// </summary>
    [ViewVariables, Access(typeof(NPCCombatSystem))]
    public Vector2? KsApproachOffset;

    /// <summary>
    ///     When <see cref="KsApproachOffset"/> is next checked to still be free.
    /// </summary>
    [ViewVariables, Access(typeof(NPCCombatSystem))]
    public TimeSpan KsApproachCheckAt;
}
