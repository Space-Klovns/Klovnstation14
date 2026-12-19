using Content.Server._KS14.NPC.Fairness;

namespace Content.Server.NPC.Systems;

/// <summary>
///     Raid NPCs fire in bursts at range: see <see cref="KsNpcBurstSystem"/>, which <c>NPCCombatSystem.Ranged.cs</c> asks before
///         each shot and tells after it.
/// </summary>
public sealed partial class NPCCombatSystem
{
    [Dependency] private KsNpcBurstSystem _ksNpcBurstSystem = default!;
}
