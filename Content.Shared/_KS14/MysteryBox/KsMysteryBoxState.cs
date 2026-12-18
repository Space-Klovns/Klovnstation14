using Robust.Shared.Serialization;

namespace Content.Shared._KS14.MysteryBox;

/// <summary>
///     The phase a mystery box is in. Driving the box's timeline: Standby → Choosing → Presenting → Expiring,
///         then CoolingDown → Standby, whether the prize was claimed or left to expire.
/// </summary>
[Serializable, NetSerializable]
public enum KsMysteryBoxState : byte
{
    /// <summary>
    ///     Closed and ready to be opened again.
    /// </summary>
    Standby,

    /// <summary>
    ///     Rolling through the pool, not yet claimable.
    /// </summary>
    Choosing,

    /// <summary>
    ///     Presenting the prize, claimable.
    /// </summary>
    Presenting,

    /// <summary>
    ///     Still claimable, but the prize is sinking back into the box.
    /// </summary>
    Expiring,

    /// <summary>
    ///     Closed, waiting out its cooldown.
    /// </summary>
    CoolingDown,
}
