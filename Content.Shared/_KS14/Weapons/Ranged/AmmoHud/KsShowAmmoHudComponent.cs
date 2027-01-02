using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Weapons.Ranged.AmmoHud;

/// <summary>
///     Shows whoever wears this, or is it, how many rounds their gun has left beside the crosshair.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsShowAmmoHudComponent : Component
{
    /// <summary>
    ///     What the display is lit in.
    /// </summary>
    [DataField]
    public Color Color = Color.FromHex("#7FD4FF");
}
