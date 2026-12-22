using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Flood.Infection;

/// <summary>
/// A body that an infector is latched onto. Only ever added to bodies without a strap of their own, along with the
/// strap that holds the infector.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsSharedFloodInfectorSystem))]
public sealed partial class KsFloodHostComponent : Component
{
    /// <summary>
    /// The infector on it.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid Infector;

    /// <summary>
    /// The action that shakes the infector off, once the host has been alive to use it.
    /// </summary>
    [DataField]
    public EntityUid? ResistAction;
}
