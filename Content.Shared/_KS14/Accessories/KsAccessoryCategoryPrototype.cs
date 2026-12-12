using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Accessories;

/// <summary>
///     A kind of accessory (armband, pin...). A <see cref="KsAccessoryHolderComponent"/> limits how many of each kind fit.
/// </summary>
[Prototype]
public sealed partial class KsAccessoryCategoryPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    ///     Name used in popups, such as "already has an armband".
    /// </summary>
    [DataField(required: true)]
    public LocId Name;
}
