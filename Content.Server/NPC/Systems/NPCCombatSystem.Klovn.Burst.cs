using Content.Server._KS14.NPC.Fairness;

namespace Content.Server.NPC.Systems;

/// <summary>
///     Raid NPCs fire in bursts at range: see <see cref="KsNpcBurstSystem"/>.
/// </summary>
public sealed partial class NPCCombatSystem
{
    [Dependency] private KsNpcBurstSystem _ksNpcBurstSystem = default!;

    /// <summary>
    ///     Whether <paramref name="shooterUid"/> is between bursts, holding fire at <paramref name="distance"/>; never for an
    ///         NPC without <see cref="KsNpcBurstSettings"/>. It keeps aiming.
    /// </summary>
    private bool KsIsPausingBurst(EntityUid shooterUid, float distance)
    {
        return _ksNpcBurstSystem.IsPausing(shooterUid, distance);
    }

    /// <summary>
    ///     Counts the round <paramref name="shooterUid"/> has just fired into its burst.
    /// </summary>
    private void KsNoteBurstShot(EntityUid shooterUid, float distance)
    {
        _ksNpcBurstSystem.NoteShot(shooterUid, distance);
    }
}
