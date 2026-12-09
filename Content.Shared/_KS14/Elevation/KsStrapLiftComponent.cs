using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Elevation;

/// <summary>
///     On a strap: whoever is buckled to it is drawn this much higher, straight up the screen whichever way it faces, as
///         someone standing on a lawn mower's deck. Unlike the strap's buckle offset, which turns with it.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class KsStrapLiftComponent : Component
{
    /// <summary>
    ///     How far up, in pixels, 32 to a tile.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Height;
}
