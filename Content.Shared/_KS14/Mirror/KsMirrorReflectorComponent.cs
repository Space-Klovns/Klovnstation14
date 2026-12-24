using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Mirror;

/// <summary>
///     Something on the floor that shows reflections of what stands over it, wherever its sprite is drawn.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class KsMirrorReflectorComponent : Component
{
    /// <summary>
    ///     Opacity of a reflection where it meets the thing it reflects, from 0 to 1. At 0, there are none.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Reflectivity = 0.5f;
}
