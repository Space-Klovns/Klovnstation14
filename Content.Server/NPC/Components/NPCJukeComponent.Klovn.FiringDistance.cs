// KS14: added in this fork
namespace Content.Server.NPC.Components;

public sealed partial class NPCJukeComponent
{
    /// <summary>
    ///     The furthest a ranged NPC backs off to shoot, if capped. See <c>JukeOperator.MaxFiringDistanceKey</c>.
    /// </summary>
    [DataField]
    public float? KsMaxFiringDistance;

    /// <summary>
    ///     The near edge of a band a ranged NPC keeps from its target, if it keeps one: between it and the furthest it
    ///         backs off to, the juke neither pulls it in nor pushes it out. See <c>JukeOperator.MinFiringDistanceKey</c>.
    /// </summary>
    [DataField]
    public float? KsMinFiringDistance;
}
