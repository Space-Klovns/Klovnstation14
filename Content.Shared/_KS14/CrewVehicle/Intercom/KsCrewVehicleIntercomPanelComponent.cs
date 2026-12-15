using Robust.Shared.GameStates;

namespace Content.Shared._KS14.CrewVehicle.Intercom;

/// <summary>
///     The intercom's switch, on a part of a crew vehicle's interior, usually its dash: anyone who can reach it
///         switches the hull's <see cref="KsCrewVehicleIntercomComponent"/> from its alternative verb, and examining
///         it says whether it is on. The interior is refused if its hull has no intercom.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsCrewVehicleIntercomPanelComponent : Component;
