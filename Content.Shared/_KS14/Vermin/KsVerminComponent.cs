using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Vermin;

/// <summary>
///     Marks a small animal (mice, rats, cockroaches): something a heavy door shuts on and a lawnmower runs over rather
///         than being stopped by it.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsVerminComponent : Component;
