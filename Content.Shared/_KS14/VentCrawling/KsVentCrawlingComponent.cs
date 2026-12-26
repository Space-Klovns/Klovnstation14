using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._KS14.VentCrawling;

/// <summary>
/// The route of someone who is inside the pipes. Where they are follows from this and the time alone, so nothing is
/// written while they move. Added by the server, and sent to nobody else.
/// </summary>
/// <seealso cref="KsVentMapComponent"/>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(KsSharedVentCrawlingSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class KsVentCrawlingComponent : Component
{
    public override bool SendOnlyToOwner => true;

    /// <summary>
    /// Where the route starts.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public KsVentLocation Origin;

    /// <summary>
    /// The vertices the route passes, in order. Empty when resting at <see cref="Origin"/>.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public List<int> Path = new();

    /// <summary>
    /// When the route was set off on.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), ViewVariables(VVAccess.ReadOnly), AutoNetworkedField, AutoPausedField]
    public TimeSpan PathStart;

    /// <summary>
    /// Tiles per second along the route.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public float Speed;

    /// <summary>
    /// The outlet the route leads to, as an index into <see cref="KsVentMapComponent.Outlets"/>.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public int? Destination;
}
