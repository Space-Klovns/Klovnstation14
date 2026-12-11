using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.WallHealer;

/// <summary>
///     A quota of treatment on each ID card, shared by every wall healer that draws on it and separate from every other.
///         See <see cref="KsWallHealerComponent.Allowance"/>.
/// </summary>
[Prototype]
public sealed partial class KsWallHealerAllowancePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    ///     What the allowance is called when a card is examined.
    /// </summary>
    [DataField(required: true)]
    public LocId Name;

    /// <summary>
    ///     The most treatment a card allows when nothing has been spent, in the units of a healer's pools.
    /// </summary>
    [DataField]
    public float Limit = 100f;

    /// <summary>
    ///     How long a fully spent allowance takes to recover.
    /// </summary>
    [DataField]
    public TimeSpan RecoveryTime = TimeSpan.FromMinutes(10);
}
