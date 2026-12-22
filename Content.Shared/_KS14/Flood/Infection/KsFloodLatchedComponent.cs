using System.Numerics;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Flood.Infection;

/// <summary>
/// An infector attached to a body. Present only while it is attached, and sent to everyone who can see it.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsFloodLatchSystem))]
public sealed partial class KsFloodLatchedComponent : Component
{
    /// <summary>
    /// The body it is attached to.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid Host;

    /// <summary>
    /// Where on the body it sits.
    /// </summary>
    [DataField]
    public Vector2 Offset = new(0f, 0.1f);
}
