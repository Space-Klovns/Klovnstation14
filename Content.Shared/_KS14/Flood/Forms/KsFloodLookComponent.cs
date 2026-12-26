using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Flood.Forms;

/// <summary>
/// A form whose sprite depends on the body it was made from.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true)]
[Access(typeof(KsSharedFloodFormSystem))]
public sealed partial class KsFloodLookComponent : Component
{
    /// <summary>
    /// The look it took from that body. Reviving keeps it.
    /// </summary>
    [DataField, AutoNetworkedField]
    public KsFloodLook Look = new();
}
