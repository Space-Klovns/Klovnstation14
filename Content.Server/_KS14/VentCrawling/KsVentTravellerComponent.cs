namespace Content.Server._KS14.VentCrawling;

/// <summary>
/// What only the server knows about someone in the pipes. Removing it takes them out.
/// </summary>
[RegisterComponent]
[Access(typeof(KsVentCrawlingSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class KsVentTravellerComponent : Component
{
    [ViewVariables]
    public KsVentNet? Net;

    [ViewVariables]
    public EntityUid? HolderUid;

    [ViewVariables]
    public EntityUid? LeaveActionUid;
}
