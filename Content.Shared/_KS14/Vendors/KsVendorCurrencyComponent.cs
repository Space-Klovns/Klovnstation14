namespace Content.Shared._KS14.Vendors;

/// <summary>
///     Names what an automated vendor's points are, for its window's prices and balance: a fence's scrip rather than
///         points. A vendor without one shows points. Set in the prototype and never changed, so not networked.
/// </summary>
[RegisterComponent]
public sealed partial class KsVendorCurrencyComponent : Component
{
    /// <summary>
    ///     The currency's name, given <c>$amount</c> to choose its plural form by: "12 scrip", «12 талонов».
    /// </summary>
    [DataField(required: true)]
    public LocId Name;
}
