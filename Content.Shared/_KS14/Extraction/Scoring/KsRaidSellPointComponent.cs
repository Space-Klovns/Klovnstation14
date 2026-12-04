using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Extraction.Scoring;

/// <summary>
///     A hatch where raid loot is sold for scrip: use an item on it. Shared and networked so the client predicts the
///         sale: with the loot stamps, it knows what sells and what it fetches.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(SharedKsRaidSellPointSystem))]
public sealed partial class KsRaidSellPointComponent : Component
{
    [DataField]
    public SoundSpecifier? SellSound;

    [DataField]
    public SoundSpecifier? RefuseSound;

    /// <summary>
    ///     Scrip paid per unit of price: the round's ledger's rate, copied here by the server so the client knows it;
    ///         null while there is no ledger and the hatch is closed. Not saved: it follows the ledger.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public float? SellRate;
}
