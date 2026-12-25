using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Flood.Infection;

/// <summary>
/// A body that an infector is latched onto.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsSharedFloodInfectorSystem), typeof(KsFloodLatchSystem))]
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
