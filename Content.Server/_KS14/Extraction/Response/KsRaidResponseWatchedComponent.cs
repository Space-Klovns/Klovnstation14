namespace Content.Server._KS14.Extraction.Response;

/// <summary>
///     On an item that lay deep enough when the raid started for a <see cref="KsRaidResponseItemTaken"/> trigger: a
///         contractor taking it sets the response off. Removed from every item once the response is set off.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidResponseSystem))]
public sealed partial class KsRaidResponseWatchedComponent : Component
{
    /// <summary>
    ///     The raid map whose response it sets off.
    /// </summary>
    [ViewVariables]
    public EntityUid RaidMapUid;

    /// <summary>
    ///     The first trigger, by index in the rule's list, that watches it.
    /// </summary>
    [ViewVariables]
    public int TriggerIndex;
}
