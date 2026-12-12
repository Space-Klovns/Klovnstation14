using Robust.Shared.GameStates;

namespace Content.Shared._KS14.SalvageTablet;

/// <summary>
///     An ore bag. Ore that enters it counts toward the ore tasks of the S.P.A.M. clipped into its slot, or of any
///         S.P.A.M. carried by whoever holds the bag.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsSalvageTabletOreBagComponent : Component
{
    /// <summary>
    ///     The item slot the tablet goes in.
    /// </summary>
    [DataField]
    public string Slot = "ks_salvage_tablet";
}
