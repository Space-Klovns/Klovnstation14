namespace Content.Server._KS14.Extraction.Response;

/// <summary>
///     On a member of the response force that has reached the core: one of those whose work at the console the override
///         depends on, and whose death or removal counts against it.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidOverrideSystem))]
public sealed partial class KsRaidOverrideCrewComponent : Component
{
    [ViewVariables]
    public EntityUid RaidMapUid;
}
