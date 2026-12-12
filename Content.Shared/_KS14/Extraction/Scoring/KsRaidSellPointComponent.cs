using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Extraction.Scoring;

/// <summary>
///     A hatch where raid loot is sold for scrip: use an item on it, or open its window. Shared and networked so the client predicts the
///         sale: with the loot stamps, it knows what sells and what it fetches.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
[Access(typeof(SharedKsRaidSellPointSystem))]
public sealed partial class KsRaidSellPointComponent : Component
{
    [DataField]
    public SoundSpecifier? SellSound;

    [DataField]
    public SoundSpecifier? RefuseSound;

    /// <summary>
    ///     Played over the sell sound when a sale completes a bounty on the board.
    /// </summary>
    [DataField]
    public SoundSpecifier? BountySound;

    /// <summary>
    ///     Scrip paid per unit of price: the round's ledger's rate, copied here by the server so the client knows it;
    ///         null while there is no ledger and the hatch is closed. Not saved: it follows the ledger.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public float? SellRate;

    /// <summary>
    ///     The key of the scrip balance on the seller's body (<c>CMVendorUserComponent.ExtraPoints</c>): the ledger's
    ///         points type, copied with the rate so the window can show the balance. Null while the hatch is closed.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public string? PointsType;
}
