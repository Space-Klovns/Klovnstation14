using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Extraction.Exits;

/// <summary>
///     Makes an extraction point a toll gate: it takes <see cref="Price"/> scrip from the contractor it lets through, and
///         refuses one who can't pay. The scrip is the round's: the gate keeps the key of the balance on the contractor's
///         body, copied from the ledger by the server as the sell hatch does, so the client knows the balance and predicts
///         the refusal. The price is taken only once the contractor is out (<c>KsExtractionPointUsedEvent</c>), so nobody
///         pays for a ride they did not get.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsSharedExtractionTollSystem))]
public sealed partial class KsExtractionTollComponent : Component
{
    /// <summary>
    ///     Scrip a ride costs. Changed only through <see cref="KsSharedExtractionTollSystem.SetPrice"/> (VV too), which
    ///         tells the gate's lamp.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public int Price = 150;

    /// <summary>
    ///     The key of the scrip balance on a contractor's body (<c>CMVendorUserComponent.ExtraPoints</c>): the ledger's
    ///         points type, copied by the server. Null while there is no ledger, and the gate is shut. Not saved: it
    ///         follows the ledger.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public string? PointsType;

    /// <summary>
    ///     Shown to someone who can't pay; takes <c>$price</c> and <c>$balance</c>.
    /// </summary>
    [DataField]
    public LocId InsufficientMessage = "ks-extraction-toll-insufficient";

    [DataField]
    public SoundSpecifier? InsufficientSound;

    /// <summary>
    ///     Shown to someone who is not a contractor, and so has no scrip.
    /// </summary>
    [DataField]
    public LocId NotContractorMessage = "ks-extraction-toll-not-contractor";

    /// <summary>
    ///     Shown while the gate has no ledger to charge.
    /// </summary>
    [DataField]
    public LocId ClosedMessage = "ks-extraction-toll-closed";

    /// <summary>
    ///     Shown to the contractor who paid, once they are through; takes <c>$price</c>.
    /// </summary>
    [DataField]
    public LocId AcceptedMessage = "ks-extraction-toll-accepted";

    [DataField]
    public SoundSpecifier? AcceptedSound;

    /// <summary>
    ///     The gate's examine line; takes <c>$price</c>.
    /// </summary>
    [DataField]
    public LocId ExamineMessage = "ks-extraction-toll-examine";
}

/// <summary>
///     Raised on a toll gate whose <see cref="KsExtractionTollComponent.Price"/> changed, for what shows it.
/// </summary>
[ByRefEvent]
public readonly record struct KsExtractionTollPriceChangedEvent;
