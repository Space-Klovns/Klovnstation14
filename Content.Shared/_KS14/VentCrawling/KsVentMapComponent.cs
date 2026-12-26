using Robust.Shared.GameStates;

namespace Content.Shared._KS14.VentCrawling;

/// <summary>
/// The pipes around someone who is inside them. Apart from <see cref="KsVentCrawlingComponent"/>, so that a new route
/// does not send all of this again. Added by the server, and sent to nobody else.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsSharedVentCrawlingSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class KsVentMapComponent : Component
{
    public override bool SendOnlyToOwner => true;

    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public KsVentTopology Topology = new();

    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public List<KsVentOutlet> Outlets = new();

    /// <summary>
    /// Different for every map, so that a request made with an older one can be told apart.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public int Revision;
}
