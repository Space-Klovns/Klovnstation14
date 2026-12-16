using Content.Server._KS14.NPC.Fairness;

namespace Content.Server.NPC.Systems;

/// <summary>
///     The draw before a first shot, for NPCs with <see cref="KsNpcFairnessComponent"/>: see <see cref="KsNpcDrawSystem"/>.
/// </summary>
public sealed partial class NPCCombatSystem
{
    [Dependency] private KsNpcDrawSystem _ksNpcDrawSystem = default!;

    /// <summary>
    ///     <paramref name="shooterUid"/> has <paramref name="targetUid"/> in sight this tick, before it turns to aim.
    /// </summary>
    private void KsNoteDrawSight(EntityUid shooterUid, EntityUid targetUid)
    {
        _ksNpcDrawSystem.NoteSight(shooterUid, targetUid);
    }

    /// <summary>
    ///     Whether <paramref name="shooterUid"/> has finished drawing on <paramref name="targetUid"/>; always for an NPC
    ///         without <see cref="KsNpcFairnessComponent"/>.
    /// </summary>
    private bool KsIsDrawn(EntityUid shooterUid, EntityUid targetUid)
    {
        return _ksNpcDrawSystem.IsDrawn(shooterUid, targetUid);
    }
}
