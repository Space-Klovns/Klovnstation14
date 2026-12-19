using Robust.Shared.GameStates;

namespace Content.Shared._KS14.InventoryRequiresOrgan;

/// <summary>
///     On an organ that does a limb's job without being shaped like one, as a chainsaw for an arm or a bun for a hand.
///         While it is in a body with <see cref="InventoryRequiresOrganComponent"/>, nothing is worn in a slot that
///         needs its category, or one it stands in for (<c>KsOrganStandsInFor</c>): no gloves on a bun, no shoe on a
///         peg. What was worn there comes off.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsImproperProstheticComponent : Component;
