using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Flood.Forms;

/// <summary>
/// Marks a Flood creature, for the whitelists that keep the Flood from hurting its own in melee. Unlike <see cref="KsFloodFormComponent"/>,
/// every client has it, so that an attacker's client can tell.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsFloodKinComponent : Component;
