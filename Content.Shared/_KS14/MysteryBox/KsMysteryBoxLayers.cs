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
    ///     The yellow rays drawn behind the prize prop (a separate client entity) while the box is open.
    /// </summary>
    Rays,
}
