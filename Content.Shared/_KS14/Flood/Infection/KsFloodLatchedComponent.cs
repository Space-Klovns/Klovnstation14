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
    /// The radius its hitbox had before, given back when it comes off.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float? LooseRadius;
}
