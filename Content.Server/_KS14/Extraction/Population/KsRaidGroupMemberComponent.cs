namespace Content.Server._KS14.Extraction.Population;

/// <summary>
///     On an NPC the raid keeps up by reinforcement, opening ones and arrivals alike: which group it counts towards.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidReinforcementSystem), typeof(KsRaidPopulationSystem))]
public sealed partial class KsRaidGroupMemberComponent : Component
{
    [ViewVariables]
    public EntityUid RaidMapUid;

    /// <summary>
    ///     A key of <see cref="KsRaidReinforcementStateComponent.Groups"/>.
    /// </summary>
    [ViewVariables]
    public KsRaidReinforcementGroupKey Group;
}
