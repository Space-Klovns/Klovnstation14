using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Extraction.Scoring;

/// <summary>
///     A scavenger token that can be cashed in where it is held, even inside a raid: used in hand, it is spent for a share of
///         what the fence would pay for it. Networked so the examine text names the share on the client.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsRaidTokenRedeemComponent : Component
{
    /// <summary>
    ///     The share of the fence's payment (the sale value times the ledger's sell rate) paid on the spot.
    /// </summary>
    [DataField]
    public float Fraction = 0.75f;
}
