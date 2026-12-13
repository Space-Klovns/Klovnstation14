using System.Numerics;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.BluespaceTear;

/// <summary>
///     A rift in space that rips open where the entity appears and knits shut again, warping what is behind it. The
///         look is all the client's (a post-shader over the entity's own sprite, which needs a layer the size of
///         <see cref="Size"/>); the server only stamps when it began.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(KsBluespaceTearSystem))]
public sealed partial class KsBluespaceTearComponent : Component
{
    /// <summary>
    ///     How long it takes from the first crack to sealed shut.
    /// </summary>
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(0.9);

    /// <summary>
    ///     The area it tears and warps, in tiles: width, height. The crack runs up and down the middle of it.
    /// </summary>
    [DataField]
    public Vector2 Size = new(1.5f, 2.5f);

    /// <summary>
    ///     How far the scene is shoved aside around the crack, beyond the gap itself, in half-heights of
    ///         <see cref="Size"/>.
    /// </summary>
    [DataField]
    public float Strength = 0.06f;

    /// <summary>
    ///     How far the crack gapes on each side at its widest, in half-heights of <see cref="Size"/>.
    /// </summary>
    [DataField]
    public float Width = 0.09f;

    /// <summary>
    ///     The glow along its lips. Alpha is how bright.
    /// </summary>
    [DataField]
    public Color Color = Color.FromHex("#b26bff");

    /// <summary>
    ///     When it began, stamped as it is put in the world, so a client that sees it late still sees it on time.
    /// </summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan? StartTime;
}
