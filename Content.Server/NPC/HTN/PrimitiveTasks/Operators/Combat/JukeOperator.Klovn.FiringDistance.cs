// KS14: added in this fork
using Content.Server.NPC.Components;

namespace Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat;

public sealed partial class JukeOperator
{
    /// <summary>
    ///     If set, the float at this blackboard key caps how far a ranged NPC backs off to shoot, however accurate its
    ///         gun: without it, a precise gun keeps the NPC at four and a half times its ideal range, sixteen tiles and
    ///         more for a rifle.
    /// </summary>
    [DataField]
    public string? MaxFiringDistanceKey;

    /// <summary>
    ///     If set, the float at this blackboard key is the near edge of a band the NPC keeps from its target, with the far
    ///         edge the distance it would otherwise back off to (capped by <see cref="MaxFiringDistanceKey"/>): inside the band
    ///         the juke neither pulls it in nor pushes it out, so it holds wherever in the band it stands, and it backs off
    ///         only nearer than this. Without it, or without the value on the blackboard, it keeps a single distance.
    /// </summary>
    [DataField]
    public string? MinFiringDistanceKey;

    private void KsApplyMaxFiringDistance(NPCBlackboard blackboard, NPCJukeComponent jukeComponent)
    {
        jukeComponent.KsMaxFiringDistance = MaxFiringDistanceKey != null &&
            blackboard.TryGetValue<float>(MaxFiringDistanceKey, out var maxFiringDistance, _entManager)
                ? maxFiringDistance
                : null;

        jukeComponent.KsMinFiringDistance = MinFiringDistanceKey != null &&
            blackboard.TryGetValue<float>(MinFiringDistanceKey, out var minFiringDistance, _entManager)
                ? minFiringDistance
                : null;
    }
}
