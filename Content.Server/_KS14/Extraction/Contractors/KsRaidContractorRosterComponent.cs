namespace Content.Server._KS14.Extraction.Contractors;

/// <summary>
///     On a raid map: the mobs deployed onto it that have not extracted, filled by
///         <see cref="Events.KsRaidDeployedEvent"/> and emptied by <see cref="Events.KsRaidExtractedEvent"/>. Read
///         through <see cref="KsRaidContractorSystem.GetContractors"/>; whether one still counts is
///         <see cref="KsRaidContractorSystem.IsPresent"/>. Raid maps are never saved, so nothing here is data.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidContractorSystem), Other = AccessPermissions.None)]
public sealed partial class KsRaidContractorRosterComponent : Component
{
    /// <summary>
    ///     The rule whose raid this map is, which extraction names (the mob has left the map by then).
    /// </summary>
    [ViewVariables]
    public EntityUid RuleUid;

    [ViewVariables]
    public HashSet<EntityUid> Contractors = new();
}
