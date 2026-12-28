using System.Numerics;

namespace Content.Client._KS14.ClownCar;

/// <summary>
///     On a clown car while its sprite is bouncing. Removing it puts the sprite back to its own scale.
/// </summary>
[RegisterComponent, UnsavedComponent]
[Access(typeof(KsClownCarBounceSystem))]
public sealed partial class KsClownCarBounceComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly)]
    public Vector2 OriginalScale;
}
