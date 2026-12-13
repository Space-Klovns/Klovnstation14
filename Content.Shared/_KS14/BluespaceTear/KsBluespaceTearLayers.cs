using Robust.Shared.Serialization;

namespace Content.Shared._KS14.BluespaceTear;

[Serializable, NetSerializable]
public enum KsBluespaceTearLayers : byte
{
    /// <summary>
    ///     A blank layer the client scales to <see cref="KsBluespaceTearComponent.Size"/>, so the sprite, and so the
    ///         post-shader drawn over it, covers the whole tear.
    /// </summary>
    Canvas,
}
