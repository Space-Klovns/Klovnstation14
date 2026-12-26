using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// A structure the Flood never turns into its own, though others of its kind are: a door to space, a vault, a windoor.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsFloodUnconvertibleComponent : Component;
