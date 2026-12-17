namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     On a target raid NPCs are shooting at: who holds a turn to fire at it, and until when
///         (<see cref="KsNpcFireTurnSystem"/>). Added with the first turn and removed with the last. Runtime only.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsNpcFireTurnSystem))]
public sealed partial class KsNpcFireTurnsComponent : Component
{
    /// <summary>
    ///     Each holder, and when its turn runs out unless it fires again.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public Dictionary<EntityUid, TimeSpan> Holders = new();
}
