using Content.Server._KS14.NPC.Fairness;

namespace Content.Server.NPC.Systems;

/// <summary>
///     Fire turns for NPCs with <see cref="KsNpcFairnessComponent.FireTurns"/>: only so many shoot one target at once. See
///         <see cref="KsNpcFireTurnSystem"/>.
/// </summary>
public sealed partial class NPCCombatSystem
{
    [Dependency] private KsNpcFireTurnSystem _ksNpcFireTurnSystem = default!;

    /// <summary>
    ///     Whether <paramref name="shooterUid"/> may take this shot at <paramref name="targetUid"/>, taking its turn if so;
    ///         always for an NPC without fire turns. Last before the shot, so a turn is only ever held by firing. Refused, it
    ///         stays <see cref="Components.CombatStatus.Normal"/>: aiming, and firing the moment a turn is free.
    /// </summary>
    private bool KsTryTakeFireTurn(EntityUid shooterUid, EntityUid targetUid)
    {
        return _ksNpcFireTurnSystem.TryTakeTurn(shooterUid, targetUid);
    }

    /// <summary>
    ///     <paramref name="shooterUid"/> has stopped fighting: whatever turn it holds is free.
    /// </summary>
    private void KsReleaseFireTurn(EntityUid shooterUid)
    {
        _ksNpcFireTurnSystem.ReleaseTurn(shooterUid);
    }
}
