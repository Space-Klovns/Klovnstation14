using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Flood.Forms;

/// <summary>
/// How a form shows what its body used to be. Shared between bodies, so never change one in place.
/// </summary>
[DataDefinition, Serializable, NetSerializable]
public sealed partial class KsFloodLook
{
    /// <summary>
    /// What the body's sprite is tinted with.
    /// </summary>
    [DataField]
    public Color Color = Color.White;

    /// <summary>
    /// How large the sprite is.
    /// </summary>
    [DataField]
    public Vector2 Scale = Vector2.One;
}
