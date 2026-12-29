using Robust.Client.Graphics;

namespace Content.Client._KS14.Storage.ClosetDoor;

/// <summary>
///     The shaders <see cref="KsClosetDoorBackOverlay"/> hides a door behind other closets with, all in the third
///         stencil bit.
/// </summary>
/// <param name="Reset">Clears the bit wherever it is drawn.</param>
/// <param name="Mask">Sets the bit under an occluder's opaque pixels.</param>
/// <param name="Clear">Clears the bit under an occluder's opaque pixels.</param>
/// <param name="Draw">Draws only where the bit is clear.</param>
/// <param name="SnapDraw">The pixel snapping shader, drawn only where the bit is clear. An instance per draw.</param>
public sealed record KsClosetDoorOcclusionShaders(
    ShaderInstance Reset,
    ShaderInstance Mask,
    ShaderInstance Clear,
    ShaderInstance Draw,
    ShaderPrototype SnapDraw);
