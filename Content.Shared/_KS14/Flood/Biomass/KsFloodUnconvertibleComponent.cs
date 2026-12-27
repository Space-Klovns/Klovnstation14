using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// A door the Flood never turns into its own, though others of its kind are: one to space, a vault's, a windoor.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsFloodUnconvertibleComponent : Component;
