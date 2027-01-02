using Content.Shared.Whitelist;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Weapons.Melee;

/// <summary>
/// For a creature that fights unarmed: an alt-attack aimed directly at a mob shoves it, and one aimed anywhere else is
/// a wide swing. Without this, an unarmed alt-attack is only ever a shove.
/// </summary>
/// <remarks>
/// Shoving also needs <c>canDisarm</c> on the creature's combat mode.
/// </remarks>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class KsShoveOrSwingComponent : Component
{
    /// <summary>
    /// Mobs that are swung at instead of shoved.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityWhitelist? SwingAt;
}
