using Robust.Shared.Serialization;

namespace Content.Shared._KS14.MysteryBox;

/// <summary>
///     The sprite layers of a mystery box, addressed from the client system each frame.
/// </summary>
[Serializable, NetSerializable]
public enum KsMysteryBoxLayers : byte
{
    /// <summary>
    ///     The crate itself: <c>wooden</c> closed, <c>woodenopen</c> while open.
    /// </summary>
    Base,

    /// <summary>
    ///     The prize prop, its texture swapped each roll and scaled/offset as it rises and sinks.
    /// </summary>
    Prize,

    /// <summary>
    ///     The yellow rays drawn over the prize while the box is open.
    /// </summary>
    Rays,
}
