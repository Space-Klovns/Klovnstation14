using Content.Shared.Roles.Components;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Flood.Hive;

/// <summary>
/// Marks the mind role of a player who belongs to the Flood.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsFloodRoleComponent : BaseMindRoleComponent;
