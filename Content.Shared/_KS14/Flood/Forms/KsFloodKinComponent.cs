using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Flood.Forms;

/// <summary>
/// A Flood creature, which other Flood creatures cannot strike or shove. Unlike <see cref="KsFloodFormComponent"/>,
/// every client has it, so that an attacker's client can tell.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsFloodKinComponent : Component;
