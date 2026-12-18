using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Doors.Components;

/// <summary>
///     On a large door (blast doors, shutters, high-security doors): vermin in its way do not stop it closing, and are gibbed
///         when it shuts on them.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsDoorGibsVerminComponent : Component;
