using Content.Server._KS14.NPC.Fairness;

namespace Content.Server.NPC.Systems;

/// <summary>
///     Raid NPCs shaken by a comrade dropping near them hold fire a moment: see <see cref="KsNpcHesitationSystem"/>.
/// </summary>
public sealed partial class NPCCombatSystem
{
    [Dependency] private KsNpcHesitationSystem _ksNpcHesitationSystem = default!;

    /// <summary>
    ///     Whether <paramref name="shooterUid"/> holds fire, shaken; never for an NPC without
    ///         <see cref="KsNpcMistakesSettings"/>. It keeps aiming.
    /// </summary>
    private bool KsIsHesitating(EntityUid shooterUid)
    {
        return _ksNpcHesitationSystem.IsHesitating(shooterUid);
    }
}
