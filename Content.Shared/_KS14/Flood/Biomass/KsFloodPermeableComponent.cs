using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Something airtight that Flood carpet creeps under all the same, such as a holofan. Anything else the Flood builds
/// is still kept off its tile.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsFloodPermeableComponent : Component;
